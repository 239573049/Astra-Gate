using Astra.Core.Clients;
using Astra.Core.Plugins;

using Astra.Clients.Config;

namespace Astra.Clients.Adapters;

/// <summary>The client adapters in <see cref="ClientKinds.All"/> order, then the clients plugins add.</summary>
public sealed class ClientAdapterRegistry
{
    public ClientAdapterRegistry(IReadOnlyList<IClientAdapter> adapters) => All = adapters;

    /// <summary>
    /// Builds the default registry for a machine environment: the built-in clients, then the clients plugins add —
    /// those loaded now (<paramref name="agents"/>), and the snapshots of plugin clients that were enabled while
    /// their plugin was here (<paramref name="remembered"/>), which can still be restored.
    /// </summary>
    public static ClientAdapterRegistry CreateDefault(ClientEnvironment env, IClientConfigStateStore store,
        IAgentPluginCatalog? agents = null, IEnumerable<AgentPluginDescriptor>? remembered = null)
    {
        var adapters = BuiltIn(env, store);
        var loaded = agents?.List() ?? [];
        foreach (var agent in loaded) adapters.Add(new PluginClientAdapter(env, store, agent, agents));
        foreach (var agent in remembered ?? [])
            if (adapters.All(a => a.Kind != ClientKinds.PluginPrefix + agent.Id))
                adapters.Add(new PluginClientAdapter(env, store, agent, null));
        return new ClientAdapterRegistry(adapters);
    }

    private static List<IClientAdapter> BuiltIn(ClientEnvironment env, IClientConfigStateStore store) =>
    [
        new CodexClientAdapter(env, store),
        new ClaudeCodeClientAdapter(env, store),
        new GeminiCliClientAdapter(env, store),
        new OpenCodeClientAdapter(env, store),
        new ClaudeDesktopClientAdapter(env, store),
        new GrokBuildClientAdapter(env, store),
        new PiClientAdapter(env, store),
        new HermesAgentClientAdapter(env, store),
        new MiniMaxCodeClientAdapter(env, store),
        new CopilotCliClientAdapter(env, store),
        new VsCodeCopilotClientAdapter(env, store),
        new CrushClientAdapter(env, store),
        new QwenCodeClientAdapter(env, store),
        new DroidClientAdapter(env, store),
        new KimiCodeClientAdapter(env, store),
        new ZedClientAdapter(env, store),
        new VsCodeCopilotClientAdapter(env, store, VsCodeFlavour.Insiders),
        new VsCodeCopilotClientAdapter(env, store, VsCodeFlavour.VsCodium),
        new OmpClientAdapter(env, store),
        new OpenCodeClientAdapter(env, store, OpenCodeFlavour.MiMoCode),
        new DeepSeekHarnessClientAdapter(env, store),
        new WorkBuddyClientAdapter(env, store),
        new WorkBuddyClientAdapter(env, store, international: true),
        new MuseCodeClientAdapter(env, store),
        new NextCoWorkClientAdapter(env, store),
        new PaseoClientAdapter(env, store),
        new ZCodeClientAdapter(env, store),
        new TKCodeClientAdapter(env, store),
        new OpenCodeClientAdapter(env, store, OpenCodeFlavour.OpenChamber),
        new OpenCodeClientAdapter(env, store, OpenCodeFlavour.DevEcoCode),
        new PiClientAdapter(env, store, PiFlavour.StepCode),
        new PiClientAdapter(env, store, PiFlavour.Aside),
        new PiClientAdapter(env, store, PiFlavour.OmO),
        new PiClientAdapter(env, store, PiFlavour.PrimeAgent),
        new PiClientAdapter(env, store, PiFlavour.Mu),
        new MothXClientAdapter(env, store),
        new PenguinHarnessClientAdapter(env, store),
        new AntigravityCliClientAdapter(env, store),        new AntigravityClientAdapter(env, store),
        new DimClientAdapter(env, store),
        new CommandCodeClientAdapter(env, store),
        new FxClientAdapter(env, store),
        new GooseClientAdapter(env, store),
        new ZooCodeClientAdapter(env, store),
        new AirClientAdapter(env, store, AirFlavour.App),
        new AirClientAdapter(env, store, AirFlavour.Plugin),
        new CopilotJetBrainsClientAdapter(env, store),
        new CodeBuddyClientAdapter(env, store),
        new QoderClientAdapter(env, store, QoderFlavour.Qoder),
        new QoderClientAdapter(env, store, QoderFlavour.QoderCn),
        new T3CodeClientAdapter(env, store),
        new PencilClientAdapter(env, store),
        new OpenPencilClientAdapter(env, store),
        new RaycastClientAdapter(env, store),
        new ObsidianClientAdapter(env, store),
        new ReasonixClientAdapter(env, store),
        new MorphClientAdapter(env, store),
        new JcodeClientAdapter(env, store),
        new VibeClientAdapter(env, store),
        new EmpryoClientAdapter(env, store),
        new NanobotClientAdapter(env, store),
        new MiniQClientAdapter(env, store),
        new PaimonClientAdapter(env, store),
        new ClineClientAdapter(env, store),
        new GrokAppClientAdapter(env, store),
        new AtomCodeClientAdapter(env, store),
        new SnowClientAdapter(env, store),
        new AnteClientAdapter(env, store),
        new CraftAgentsClientAdapter(env, store),
        new TuanjieCoworkClientAdapter(env, store),
        new LiveAgentClientAdapter(env, store),
        new OpenMausBotClientAdapter(env, store),
        new AstrBotClientAdapter(env, store),
        new QwenPawClientAdapter(env, store),
        new OpenClawClientAdapter(env, store),
        new OpenBotClientAdapter(env, store),
        new OctopusClientAdapter(env, store),
    ];

    public IReadOnlyList<IClientAdapter> All { get; }

    public IClientAdapter? Get(string kind) => All.FirstOrDefault(a => string.Equals(a.Kind, kind, StringComparison.Ordinal));

    public IClientAdapter Require(string kind) =>
        Get(kind) ?? throw new KeyNotFoundException($"Unknown client kind '{kind}'.");
}
