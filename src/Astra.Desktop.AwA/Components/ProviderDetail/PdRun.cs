using Astra.Desktop.Core.Api;
using Astra.Desktop.Shell;

namespace Astra.Desktop.Components.ProviderDetail;

/// <summary>Runs what the user asked for on the providers pages: a refusal, or a server that does not answer, is an error toast with its message.</summary>
internal static class PdRun
{
    /// <summary>Whether <paramref name="e"/> is a failure of the request rather than of this program.</summary>
    public static bool IsRequestFailure(Exception e) => e is ApiException or HttpRequestException or TaskCanceledException;

    /// <summary>Runs <paramref name="work"/>; true when it succeeded.</summary>
    public static async Task<bool> TryAsync(PageContext ctx, Func<Task> work)
    {
        try
        {
            await work();
            return true;
        }
        catch (Exception e) when (IsRequestFailure(e))
        {
            ctx.Feedback.Error(e.Message);
            return false;
        }
    }
}
