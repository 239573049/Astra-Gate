using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using Astra.Core;
using Astra.Core.Clients;
using Astra.Gateway.Pipeline;

namespace Astra.Server.Api;

/// <summary>
/// Runs the settings page's proxy probe. Candidate values are used for this one request only; the saved
/// proxy password is decrypted in memory, never put into the result, and the reported proxy URL has no userinfo.
/// </summary>
public sealed class ProxyTestService(SettingsService settings, ISecretProtector secrets)
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(10);

    public async Task<ProxyTestResultDto> TestAsync(ProxyTestRequest? input, CancellationToken ct)
    {
        var saved = settings.Current;
        input ??= new ProxyTestRequest();
        var mode = input.Mode ?? saved.ProxyMode;
        var bypass = input.Bypass ?? saved.ProxyBypass;
        var username = input.Username ?? saved.ProxyUsername;
        string? password = null;

        var rawUrl = input.Url ?? saved.ProxyUrl;
        string? url = rawUrl;
        if (input.Url is not null && Uri.TryCreate(input.Url.Trim(), UriKind.Absolute, out var pasted) && pasted.UserInfo.Length > 0)
        {
            // Accept the same paste shape the settings editor accepts: credentials travel in the proxy URL.
            var parts = pasted.UserInfo.Split(':', 2);
            username = input.Username ?? Uri.UnescapeDataString(parts[0]);
            if (input.Password is null && parts.Length > 1) password = Uri.UnescapeDataString(parts[1]);
            url = pasted.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped);
        }

        if (input.Password is { Length: > 0 }) password = input.Password;
        else if (mode == SystemProxy.ModeCustom && input.Password is null && password is null && input.UseSavedPassword != false
                 && !string.IsNullOrEmpty(username) && !string.IsNullOrEmpty(saved.ProxyPasswordProtected))
        {
            try { password = secrets.Unprotect(saved.ProxyPasswordProtected); }
            catch (Exception ex) when (ex is FormatException or System.Security.Cryptography.CryptographicException)
            {
                password = null;
            }
        }

        if (mode is not (SystemProxy.ModeSystem or SystemProxy.ModeCustom or SystemProxy.ModeDirect))
            throw new AdminApiException(400, "proxyMode must be system, custom or direct");
        var targetText = input.Target?.Trim();
        if (!Uri.TryCreate(string.IsNullOrEmpty(targetText) ? "https://www.gstatic.com/generate_204" : targetText,
                UriKind.Absolute, out var target) || target.Scheme is not ("http" or "https") || target.Host.Length == 0)
            throw new AdminApiException(400, "target must be an absolute http(s) URL");
        if (!string.IsNullOrEmpty(target.UserInfo) || !string.IsNullOrEmpty(target.Fragment))
            throw new AdminApiException(400, "target must not carry credentials or a fragment");
        if (mode == SystemProxy.ModeCustom)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var custom) || custom.Scheme is not ("http" or "https" or "socks5") || custom.Host.Length == 0)
                throw new AdminApiException(400, "Invalid HTTP/SOCKS proxy URL");
        }

        var resolution = SystemProxy.Inspect(mode, url, bypass, target);
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectTimeout = ProbeTimeout,
            AutomaticDecompression = DecompressionMethods.None,
            UseProxy = false,
        };
        IWebProxy? proxyObject = null;
        if (resolution.Proxy is not null && Uri.TryCreate(url, UriKind.Absolute, out var proxyUri) && resolution.Source == "custom")
        {
            NetworkCredential? credential = null;
            if (!string.IsNullOrEmpty(username) || !string.IsNullOrEmpty(password))
                credential = new NetworkCredential(username ?? "", password ?? "");
            proxyObject = SystemProxy.CreateProxy(proxyUri, bypass, credential);
        }
        else if (resolution.Proxy is not null && resolution.Mode == SystemProxy.ModeSystem)
        {
            proxyObject = SystemProxy.SystemSource();
        }
        if (proxyObject is not null)
        {
            handler.Proxy = proxyObject;
            handler.UseProxy = true;
        }

        using (handler)
        using (var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan })
        {
            var started = Stopwatch.GetTimestamp();
            int? statusCode = null;
            string? error = null;
            string? stage = null;
            var success = false;
            try
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
                linked.CancelAfter(ProbeTimeout);
                using var message = new HttpRequestMessage(HttpMethod.Get, target);
                using var response = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, linked.Token);
                statusCode = (int)response.StatusCode;
                success = statusCode is < 500 and not 407;
                if (!success)
                {
                    stage = statusCode == 407 ? "proxy" : "http";
                    error = $"HTTP {statusCode}";
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                stage = "timeout";
                error = "The probe timed out";
            }
            catch (HttpRequestException ex)
            {
                stage = Stage(ex);
                error = Clean(ex.Message, password);
            }
            catch (AuthenticationException ex)
            {
                stage = "tls";
                error = Clean(ex.Message, password);
            }
            var latency = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;

            string? egress = null;
            if (success)
            {
                egress = await EgressAsync(client, ct);
                SystemProxy.RememberEgress(resolution, egress);
            }
            return new ProxyTestResultDto(success, resolution.Mode, resolution.Source, resolution.Proxy, resolution.Bypassed,
                target.ToString(), statusCode, latency, stage, error, egress);
        }
    }

    /// <summary>Asks an IP echo service through the same handler. Failure never turns a successful target probe into a failure.</summary>
    private static async Task<string?> EgressAsync(HttpClient client, CancellationToken ct)
    {
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linked.CancelAfter(TimeSpan.FromSeconds(6));
            var text = await client.GetStringAsync(new Uri("https://api.ipify.org/"), linked.Token);
            return IPAddress.TryParse(text.Trim(), out var ip) ? ip.ToString() : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or AuthenticationException)
        {
            return null;
        }
    }

    private static string Stage(HttpRequestException ex)
    {
        for (Exception? current = ex; current is not null; current = current.InnerException)
        {
            if (current is AuthenticationException) return "tls";
            if (current is SocketException socket)
                return socket.SocketErrorCode is SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain
                    ? "dns" : "connect";
        }
        return "network";
    }

    private static string Clean(string message, string? password) =>
        string.IsNullOrEmpty(password) ? message : message.Replace(password, "***", StringComparison.Ordinal);
}
