using Astra.Api.Contracts;
using Astra.Desktop.Core.Shell;

namespace Astra.Desktop.Components.Requests;

/// <summary>What the table's cells need besides their row: the clock (today's rows show seconds, a waiting request counts up) and the provider list (icons).</summary>
public sealed class RequestTableContext
{
    /// <summary>The page's clock.</summary>
    public required IClock Clock { get; init; }

    /// <summary>A provider by id, for its icon (a request row names its provider but not its icon).</summary>
    public required Func<string?, ProviderDto?> Provider { get; init; }

    /// <summary>The zone times are shown in; null = the machine's (tests pin UTC, the web capture's zone).</summary>
    public TimeZoneInfo? TimeZone { get; set; }
}
