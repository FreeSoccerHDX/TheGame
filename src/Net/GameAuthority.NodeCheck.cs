using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.36 (playtest: "ein Arbeiter hat einen Baum gefällt, der nicht da war, bekam nichts und suchte sich einen neuen"):
// a felled natural tree whose stump was cleared and then replanted holds a SAPLING state (Active, 0 units, Plant not
// grown). The cached work-area node lists (NodesAround) and a worker's cached node facts still knew the old natural
// tree of that cell, and IsDepleted said "not depleted", so workers walked to a tree that was not there, played the
// felling animation and harvested nothing. Every "is the node still there" test of the unit and job code goes
// through NodeGone now: depleted OR a growing sapling.
public sealed partial class GameAuthority
{
    /// <summary>The node cannot be worked: felled/mined out, or the cell holds a sapling that is still growing.</summary>
    bool NodeGone(ResourceId id) =>
        Changes.TryGet(id, out var s) && (s.Status == NodeStatus.Depleted || ForestryRules.IsSapling(s));
}
