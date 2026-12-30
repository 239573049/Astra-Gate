---
name: desktop-catalog-aot
description: Large localization switches spend minutes in the native compiler, and catalog order affects the lookup cost
type: project
updated: 2026-12-30
source: session
evidence: ["scripts/gen-desktop-i18n.mjs", "src/Astra.Desktop.Core/I18n/Messages.g.cs:Messages", "tests/Astra.Desktop.Tests/I18n/LocTests.cs:Catalogs_have_the_same_keys_and_no_empty_strings"]
---
On 2026-12-30, with .NET 11.0.101 on osx-arm64, a tiny app that looked up all 3,931
keys in both languages reproduced the desktop Native AOT build slowdown. With one switch
per language the compiler was still running after ten minutes. The same probe with one
switch per contiguous run of a prefix published in about 32 seconds under local load.

**Why** Samples showed the native compiler spending its time redirecting flow graph
edges. Splitting every 512 keys helped compilation, but made repeated lookups slower
because several unrelated switches had to be tried. Splitting on changes of prefix
preserved source order, avoided a runtime dictionary and let the largest matching
block run first.

**How to apply** Keep the web catalog as the source. If the grouping changes, measure
publish time and full-catalog lookup separately. Check both generated functions directly
for every key. The resolver's fallback can hide a missing translation.
