---
name: gateway-body-lifetime
description: When a long-running stream can release its history and which fields translated Responses replies still need
type: project
updated: 2026-12-30
source: session
evidence: ["scripts/relay-memory.mjs", "src/Astra.Gateway/Pipeline/GatewayPipeline.cs:HandleAsync", "src/Astra.Gateway/Pipeline/RequestBody.cs:PooledContent", "src/Astra.Gateway/Protocol/Ir.cs:UnifiedRequest.ReleaseHistory", "src/Astra.Gateway/Protocol/Responses/ResponsesResponseEncoder.cs", "tests/Astra.Gateway.Tests/Codecs/EncodeTwiceTests.cs", "tests/Astra.Server.IntegrationTests/RelayGatewayTests.cs:Translated_responses_echo_nested_tools_and_metadata_after_sending_the_history"]
---
On 2026-12-30, five alternating runs of the osx-arm64 Native AOT relay against a loopback upstream
gave these process medians in MiB. Each run warmed up with 40 calls, uploaded 16 requests one at a
time and held every reply after the first heartbeat. The figures describe this point during active
streams. Pool reuse, the shape of the prompt and simultaneous uploads can all change the result.

| Request | RSS before → after | macOS physical footprint before → after |
|---|---|---|
| Chat, 2 MiB history | 152.7 → 96.7 | 114.8 → 59.0 |
| Responses to Chat, 2 MiB history | 256.2 → 97.6 | 218.5 → 59.8 |
| Chat, 1.75 MiB user text with quotes and newlines | 199.6 → 96.9 | 162.1 → 59.2 |

**Why** The gateway needs the history for failover, but keeping it throughout generation tied the
number of large rented buffers to the number of open streams. A small managed allocation count on a
warm pool does not reveal this. Estimation and fingerprinting also used to clone the conversation or
decode an entire escaped string to count characters or read a prefix. On translated requests, a
2 MiB ASCII string made the JSON writer grow a 4 MiB output buffer to 8 MiB in anticipation of
UTF-16 to UTF-8 expansion. Reusing the original JSON value kept the buffer at 4 MiB.

**How to apply** Keep the input until the final provider decision. In-flight writes hold their own
reference via `PooledContent`. Only enable `BorrowText` for a request whose input document lives
through every attempt. When forwarding a single text part, `ToJson()` gives each attempt its own node
without turning the value into a string. The translated Responses encoder echoes detached tool schemas, metadata
and options after the input document has been disposed. Check that any new echo field is independent
of the original document. Run `node scripts/relay-memory.mjs /path/to/astra-server` for each build,
then repeat with `--responses` and separately with `--escaped`. On macOS add `--footprint` for vmmap.
Use `--parallel` to measure simultaneous uploads separately. The median peak physical footprint
through the sampling point for simultaneous Responses to Chat was 260.6 → 117.5 MiB.
For repeated bursts in one process use `--responses --parallel --waves 20 --footprint`. In three
independent runs per build, each handling 320 requests, the median physical peak up to the final
sample was 615.5 → 134.9 MiB and the median RSS 300 ms after draining was 467.4 → 148.9 MiB.
