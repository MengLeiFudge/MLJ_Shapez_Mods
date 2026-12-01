using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Game.Buildings.BeltPort;
using Game.Content.Features.Signals;
using Game.Content.Features.Signals.Connections;
using Game.Content.Features.Signals.Conductor;
using Game.Content.Features.Signals.Simulation;
using Game.Content.Features.SpacePaths;
using Game.Content.AtomicIslands.Conveyors;
using Game.Content.AtomicIslands.Mergers;
using Game.Content.AtomicIslands.Splitter;
using Game.Core.Map.Simulation.Clustering;
using Game.Core.Simulation;
using Game.Core.Simulation.Buffers;
using HarmonyLib;

namespace Shapez2Performance;

internal sealed class MegaClusterPlan
{
    internal const int MinimumNodes = 4096;
    private const int MinimumBlock = 512;
    private const int OriginalMaximumBlocks = 8;
    private const int MaximumBlocks = 32;

    // 中心交付、火车、全局信道以及其他未列出的模拟留在主干。
    private static readonly HashSet<string> LocalTypes = new(StringComparer.Ordinal)
    {
        "BeltFilterSimulation", "BeltLift1LayerSimulation", "BeltLift2LayerSimulation", "BeltPortReceiverDisabledSimulation",
        "BeltPortTransferSimulation", "BeltReaderSimulation", "ConstantSignalSimulation", "CrystalGeneratorSimulation",
        "DisplaySimulation", "FluidNetworkSimulation", "FluidPortTransferSimulation", "FullCutterSimulation",
        "Game.Content.AtomicBuildings.Splitters.OverflowSplitterSimulation", "Game.Content.BuildingPath.Simulation.ConveyorPathSimulation",
        "HalvesSwapperSimulation", "ItemProducerSimulation", "LogicGateAndSimulation", "LogicGateCompareSimulation", "LogicGateIfSimulation",
        "LogicGateNotSimulation", "LogicGateOrSimulation", "LogicGateXOrSimulation", "MergerSimulation", "MixerSimulation", "PinPusherSimulation",
        "PipeGateSimulation", "RotatorSimulation", "SignalNetworkSimulation", "SignalPortTransferSimulation", "SpaceBeltPortReceiverSimulation",
        "SpaceBeltPortSenderSimulation", "SpaceFluidPortReceiverSimulation", "SpaceFluidPortSenderSimulation", "SpacePathInputBufferSimulation",
        "SpacePathOutputBufferSimulation", "Splitter1To2Simulation", "Splitter1To3Simulation", "SplitterTShapeSimulation", "StackerSimulation",
        "TopmostPainterSimulation", "Virtual1In1OutSimulation", "Virtual1In2OutSimulation", "Virtual2In1OutSimulation", "Virtual2In2OutSimulation",
    };

    // 按实际类型放行。按钮读取交互配置，太空垃圾站有交付回调，两者保留在主干。
    private static readonly HashSet<Type> AdditionalLocalTypes = new()
    {
        typeof(HalfCutterSimulation), typeof(FluidStorageSimulation), typeof(BeltPortSenderBlockedSimulation),
        typeof(BeltPortSenderDiscardSimulation), typeof(FluidPortDiscardSimulation), typeof(FluidProducerSimulation),
        typeof(SpaceConveyorSimulation), typeof(SpaceMergerSimulation), typeof(SpaceSplitterSimulation),
        typeof(PathMergerSimulation), typeof(PathSplitterSimulation),
    };

    internal readonly SimulationNode[] Main;
    internal readonly SimulationNode[][] Blocks;
    internal readonly int EarlyBlockCount;
    internal readonly IUpdatableSimulation?[]? MainUpdates;
    internal readonly IUpdatableSimulation?[][]? BlockUpdates;

    private MegaClusterPlan(SimulationNode[] main, SimulationNode[][] blocks, int earlyBlocks, bool cacheUpdates)
    {
        Main = main;
        Blocks = blocks;
        EarlyBlockCount = earlyBlocks;
        if (cacheUpdates)
        {
            MainUpdates = Array.ConvertAll(main, static node => node.Updatable);
            BlockUpdates = Array.ConvertAll(blocks, static block => Array.ConvertAll(block, static node => node.Updatable));
        }
    }

    internal static MegaClusterPlan? Build(SimulationCluster cluster, List<SimulationNode> order, int workers, bool cacheUpdates, bool splitMain)
    {
        splitMain &= workers > 1;
        var graph = new Dependencies(order.Count);
        var signalEdges = new List<(int From, int To, ISignalProvider Provider, ISignalReceiver Receiver)>();
        var signalInputs = new Dictionary<ISignalReceiver, int>(ByReference.Instance);
        var signalOutputs = new Dictionary<ISignalProvider, int>(ByReference.Instance);
        var buffers = new Dictionary<object, (int First, int Inputs, int Outputs)>(ByReference.Instance);
        var lanes = new LaneOwners(graph, buffers);
        for (int i = 0; i < order.Count; i++)
        {
            SimulationNode node = order[i];
            if (node == null || node.UpdateIndex != i || node.Cluster != cluster) return null;
            var simulation = node.Simulation.Simulation;
            Type type = simulation.GetType();
            bool local = type.Assembly == typeof(BeltFilterSimulation).Assembly && LocalTypes.Contains(type.FullName);
            if (node.Updatable != null && !local && (workers == 0 || !AdditionalLocalTypes.Contains(type)))
                graph.Pin(i);
            lanes.Node = i;
            if (simulation is IItemReceiver or IItemProvider) lanes.Add(simulation);
            if (simulation is IItemSimulation items)
            {
                // 废弃端口的工厂直接用 InputLane，未实现 IItemSimulation.GetItemReceiver。
                if (workers == 0 || items is not BeltPortSenderDiscardSimulation)
                    for (int j = 0; j < items.NumItemReceivers; j++) lanes.Add(items.GetItemReceiver(j));
                for (int j = 0; j < items.NumItemProviders; j++) lanes.Add(items.GetItemProvider(j));
                items.TraverseLanes(lanes);
            }
            if (simulation is IItemBundleSimulation bundles)
            {
                bundles.TraverseLanes(lanes);
                if (workers > 0 && bundles is SpaceMergerSimulation or SpaceSplitterSimulation)
                    lanes.AddBundleEndpoints(bundles);
            }
            if (simulation is IBeltSimulationWithBufferInput input) AddBuffer(input.BufferInput, output: false, i);
            if (simulation is IBeltSimulationWithBufferOutput output) AddBuffer(output.BufferOutput, output: true, i);
            if (simulation is ISignalSimulation signals)
            {
                for (int j = 0; j < signals.NumSignalReceivers; j++)
                    JoinOwners(signals.GetSignalReceiver(j), i, signalInputs);
                for (int j = 0; j < signals.NumSignalProviders; j++)
                    JoinOwners(signals.GetSignalProvider(j), i, signalOutputs);
            }

            for (int j = 0; j < node.Connectors.Count; j++)
            {
                var edge = node.Connectors[j];
                var connector = node.Simulation.GetConnector(j);
                if (connector is IItemReceiverConnector receiver) lanes.Add(receiver.Receiver);
                if (connector is IItemProviderConnector provider) lanes.Add(provider.Provider);
                if (connector is ISignalReceiverConnector signalInput) JoinOwners(signalInput.Receiver, i, signalInputs);
                if (connector is ISignalProviderConnector signalOutput) JoinOwners(signalOutput.Provider, i, signalOutputs);
                if (edge.ConnectedNode is not { } other) continue;
                if (other.Cluster != cluster) return null;
                int to = other.UpdateIndex;
                if ((uint)to >= (uint)order.Count || order[to] != other) return null;
                if (to <= i) continue;
                var counterpart = edge.ConnectedConnector;
                if (connector is ISignalProviderConnector p && p.Provider is SignalConductorOutput &&
                    counterpart is ISignalReceiverConnector r && r.Receiver is SignalConductorInput buffer &&
                    ReferenceEquals(p.Provider.Next, buffer) &&
                    !(counterpart is ISignalProviderConnector reverse && connector is ISignalReceiverConnector target && ReferenceEquals(reverse.Provider.Next, target.Receiver)))
                {
                    graph.Edge(i, to);
                    signalEdges.Add((i, to, p.Provider, buffer));
                }
                else graph.Tie(i, to);
            }
        }
        // 同簇收发端按缓冲对象合并。只有一端的原版缓冲沿用世界图的跨簇队列。
        foreach (var buffer in buffers.Values)
        {
            if (buffer.Inputs > 1 || buffer.Outputs > 1)
                graph.Pin(buffer.First);
            if (splitMain && buffer.Inputs + buffer.Outputs == 1)
                graph.MarkExternalBuffer(buffer.First);
        }

        var forward = new HashSet<ISignalProvider>(ByReference.Instance);
        foreach (var edge in signalEdges)
        {
            graph.Tie(edge.To, signalInputs[edge.Receiver]);
            forward.Add(edge.Provider);
        }
        foreach (var (provider, from) in signalOutputs)
        {
            if (provider.Next is not { } receiver || forward.Contains(provider)) continue;
            if (!signalInputs.TryGetValue(receiver, out int to)) return null;
            graph.Tie(from, to);
        }
        if (!lanes.CloseEdges()) return null;
        int[]? parts = graph.FindBlocks(workers, splitMain, out int terminalBlocks);
        if (parts == null) return null;

        var groups = Enumerable.Range(0, parts.Max() + 1).Select(_ => new List<SimulationNode>()).ToArray();
        for (int i = 0; i < parts.Length; i++) groups[parts[i]].Add(order[i]);
        int boundaries = 0;
        foreach (var edge in signalEdges)
        {
            int from = parts[edge.From], to = parts[edge.To];
            if (from == to)
                continue;
            boundaries++;
            // 跨块信号沿执行阶段前进，同阶段的各块各自持有输入缓冲。
            if (from != 0 && (from <= terminalBlocks || to == 0 || to > terminalBlocks))
                return null;
        }
        if (boundaries == 0)
            return null;
        var blocks = groups.Skip(terminalBlocks + 1).OrderByDescending(group => group.Count)
            .Concat(groups.Skip(1).Take(terminalBlocks).OrderByDescending(group => group.Count))
            .Select(group => group.ToArray()).ToArray();
        return new MegaClusterPlan(groups[0].ToArray(), blocks, blocks.Length - terminalBlocks, cacheUpdates);

        void JoinOwners<T>(T? key, int nodeIndex, Dictionary<T, int> owners) where T : class
        {
            if (key == null) { graph.Pin(nodeIndex); return; }
            if (owners.TryGetValue(key, out int prior)) graph.Tie(nodeIndex, prior);
            else owners.Add(key, nodeIndex);
        }
        void AddBuffer(object? key, bool output, int index)
        {
            if (key is not SimulationBuffer<IBeltItem>) { graph.Pin(index); return; }
            if (buffers.TryGetValue(key, out var entry)) graph.Tie(index, entry.First);
            else entry.First = index;
            buffers[key] = (entry.First, entry.Inputs + (output ? 0 : 1), entry.Outputs + (output ? 1 : 0));
        }
    }

    private sealed class LaneOwners : IItemLaneTraverser
    {
        private readonly Dependencies _graph;
        private readonly Dictionary<object, (int First, int Inputs, int Outputs)> _buffers;

        internal LaneOwners(Dependencies graph, Dictionary<object, (int First, int Inputs, int Outputs)> buffers)
        {
            _graph = graph;
            _buffers = buffers;
        }

        private static readonly AccessTools.FieldRef<SplittingItemDistributor, IItemReceiver[]> Outputs =
            AccessTools.FieldRefAccess<SplittingItemDistributor, IItemReceiver[]>(
                PatchGuard.RequireField(typeof(SplittingItemDistributor), "NextLanes", typeof(IItemReceiver[])));
        private static readonly AccessTools.FieldRef<SimulationBufferItemReceiver, ISimulationBufferInput<IBeltItem>> Buffer =
            AccessTools.FieldRefAccess<SimulationBufferItemReceiver, ISimulationBufferInput<IBeltItem>>(
                PatchGuard.RequireField(typeof(SimulationBufferItemReceiver), "BufferInput",
                    typeof(ISimulationBufferInput<IBeltItem>)));
        internal int Node;
        private readonly Dictionary<object, int> _owners = new(ByReference.Instance);
        private readonly Dictionary<IItemProvider, int> _providers = new(ByReference.Instance);

        public void Traverse(IItemLane lane) => Add(lane);

        internal void Add(object? endpoint)
        {
            if (endpoint == null) return;
            if (_owners.TryGetValue(endpoint, out int owner)) _graph.Tie(Node, owner);
            else _owners.Add(endpoint, Node);
            if (endpoint is IItemProvider provider) _providers[provider] = Node;
        }

        internal void AddBundleEndpoints(IItemBundleSimulation simulation)
        {
            // 合流器的 DummyLane 和分流器的分发器都可以转交物品，TraverseLanes 不会枚举它们。
            for (short lane = 0; lane < 4; lane++)
            {
                for (short layer = 0; layer < 3; layer++)
                {
                    for (int i = 0; i < simulation.NumItemReceiverBundles; i++)
                        Add(simulation.GetItemReceiverBundle(i).GetReceiver(lane, layer));
                    for (int i = 0; i < simulation.NumItemProviderBundles; i++)
                        Add(simulation.GetItemProviderBundle(i).GetSender(lane, layer));
                }
            }
        }

        internal bool CloseEdges()
        {
            foreach (var (provider, from) in _providers)
            {
                if (provider.NextLane is not { } target) continue;
                if (_owners.TryGetValue(target, out int to)) _graph.Tie(from, to);
                else if (target is SplittingItemDistributor split)
                {
                    foreach (IItemReceiver downstream in Outputs(split))
                        if (_owners.TryGetValue(downstream, out int owner)) _graph.Tie(from, owner);
                        else return false;
                }
                else if (target is SimulationBufferItemReceiver adapter && _buffers.TryGetValue(Buffer(adapter), out var buffer))
                    _graph.Tie(from, buffer.First);
                else return false;
            }
            return true;
        }
    }

    private sealed class ByReference : IEqualityComparer<object>
    {
        internal static readonly ByReference Instance = new();
        bool IEqualityComparer<object>.Equals(object? x, object? y) => ReferenceEquals(x, y);
        int IEqualityComparer<object>.GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
    }

    private sealed class Dependencies
    {
        private readonly List<int>?[] _out;
        private readonly List<int>?[] _in;
        private readonly bool[] _pinned;
        private HashSet<int>? _externalBuffers;

        internal void MarkExternalBuffer(int node) => (_externalBuffers ??= new()).Add(node);

        internal Dependencies(int size)
        {
            _out = new List<int>?[size];
            _in = new List<int>?[size];
            _pinned = new bool[size];
        }

        internal void Pin(int i) => _pinned[i] = true;
        internal void Tie(int a, int b) { if (a != b) { Edge(a, b); Edge(b, a); } }
        internal void Edge(int a, int b) { (_out[a] ??= new List<int>(4)).Add(b); (_in[b] ??= new List<int>(4)).Add(a); }

        internal int[]? FindBlocks(int workers, bool splitMain, out int terminalBlocks)
        {
            terminalBlocks = 0;
            // 把相互依赖的节点收进同一个强连通分量，再只切出没有回写的末端支路。
            int size = _out.Length;
            var visited = new bool[size];
            var order = new List<int>(size);
            var stack = new Stack<(int Node, int Next)>();
            for (int root = 0; root < size; root++)
            {
                if (visited[root]) continue;
                visited[root] = true;
                stack.Push((root, 0));
                while (stack.TryPop(out var cursor))
                {
                    var edges = _out[cursor.Node];
                    if (edges == null || cursor.Next == edges.Count) { order.Add(cursor.Node); continue; }
                    stack.Push((cursor.Node, cursor.Next + 1));
                    int next = edges[cursor.Next];
                    if (visited[next]) continue;
                    visited[next] = true;
                    stack.Push((next, 0));
                }
            }
            var components = new List<Component>();
            var componentOf = Enumerable.Repeat(-1, size).ToArray();
            var reverse = new Stack<int>();
            for (int i = order.Count - 1; i >= 0; i--)
            {
                int root = order[i];
                if (componentOf[root] >= 0) continue;
                int id = components.Count;
                var component = new Component();
                components.Add(component);
                componentOf[root] = id;
                reverse.Push(root);
                while (reverse.TryPop(out int node))
                {
                    component.Count++;
                    component.Pinned |= _pinned[node];
                    if (_in[node] is not { } edges) continue;
                    foreach (int next in edges)
                    {
                        if (componentOf[next] >= 0) continue;
                        componentOf[next] = id;
                        reverse.Push(next);
                    }
                }
            }
            for (int i = 0; i < size; i++)
            {
                int id = componentOf[i];
                if (_out[i] is not { } edges) continue;
                foreach (int j in edges)
                {
                    int target = componentOf[j];
                    if (target != id) (components[id].Outgoing ??= new HashSet<int>()).Add(target);
                }
            }

            var candidates = Enumerable.Range(0, components.Count).Where(i => components[i].Count >= MinimumBlock)
                .OrderByDescending(i => components[i].Count);
            int blocks = 0;
            int limit = size / (workers == 0 ? 5 : 2);
            int maximumBlocks = workers == 0 ? OriginalMaximumBlocks : Math.Clamp(workers, OriginalMaximumBlocks, MaximumBlocks);
            var pending = new Stack<int>();
            var closure = new HashSet<int>();
            foreach (int seed in candidates)
            {
                if (components[seed].Block != 0) continue;
                pending.Clear();
                closure.Clear();
                pending.Push(seed);
                int weight = 0;
                bool valid = true;
                while (pending.TryPop(out int i))
                {
                    if (!closure.Add(i)) continue;
                    Component c = components[i];
                    weight += c.Count;
                    if (c.Pinned || c.Block != 0 || weight > limit) { valid = false; break; }
                    if (c.Outgoing != null)
                        foreach (int next in c.Outgoing) pending.Push(next);
                }
                if (!valid) continue;
                blocks++;
                foreach (int member in closure) components[member].Block = blocks;
                if (blocks == maximumBlocks) break;
            }
            if (blocks < 2) return null;

            // 前驱的全部下游都在同一支路时，可以一并移入支路。
            for (int i = components.Count - 1; i >= 0; i--)
            {
                Component c = components[i];
                if (c.Pinned || c.Block != 0 || c.Outgoing == null) continue;
                int block = components[c.Outgoing.First()].Block;
                if (block != 0 && c.Outgoing.All(j => components[j].Block == block)) c.Block = block;
            }
            terminalBlocks = blocks;
            if (splitMain)
            {
                if (_externalBuffers != null)
                    foreach (int node in _externalBuffers)
                        components[componentOf[node]].ExternalBuffer = true;
                SplitMain(components, blocks);
            }
            return componentOf.Select(c => components[c].Block).ToArray();
        }

        private static void SplitMain(List<Component> components, int blocks)
        {
            int count = components.Count;
            var movable = new bool[count];
            // 钉住外部缓冲端、全局节点以及所有先于它们执行的信号前驱。
            for (int i = count - 1; i >= 0; i--)
            {
                var component = components[i];
                movable[i] = component.Block == 0 && !component.Pinned && !component.ExternalBuffer &&
                    (component.Outgoing == null || component.Outgoing.All(next => next > i && (components[next].Block != 0 || movable[next])));
            }

            var parents = Enumerable.Range(0, count).ToArray();
            for (int i = 0; i < count; i++)
            {
                if (!movable[i] || components[i].Outgoing is not { } targets)
                    continue;
                foreach (int target in targets)
                    if (movable[target])
                        parents[FindRoot(i)] = FindRoot(target);
            }
            // 将耦合的单向链保留在同一个块里，整个阶段只汇合一次。
            var groups = Enumerable.Range(0, count).Where(i => movable[i]).GroupBy(FindRoot)
                .Where(group => group.Sum(i => components[i].Count) >= MinimumBlock).ToArray();
            if (groups.Length < 2)
                return;
            foreach (var group in groups)
            {
                blocks++;
                foreach (int component in group)
                    components[component].Block = blocks;
            }

            int FindRoot(int i)
            {
                while (i != parents[i])
                {
                    parents[i] = parents[parents[i]];
                    i = parents[i];
                }
                return i;
            }
        }

        private sealed class Component
        {
            internal int Count, Block;
            internal bool ExternalBuffer;
            internal bool Pinned;
            internal HashSet<int>? Outgoing;
        }
    }
}
