using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.36 damaged buildings (playtest): below 20 % health (DefenseRules.Wrecked) a building does not work. The ticks
// skip it (stations and machines in StepSimBuildings, training, research, towers, power output, the job board and
// WorkStep send workers away, IsDropOff refuses deliveries); the hero's commands on it are refused here with a
// notice. A repair (workers via the job board, the hero by a click) makes it work again above 20 %.
public sealed partial class GameAuthority
{
    /// <summary>Commands refused because their building was wrecked (tests, server log).</summary>
    public int WreckedRefusals { get; private set; }
    /// <summary>(netId, building id, command name) of a refused command (server log via Main).</summary>
    public event System.Action<int, long, string> WreckedRefusedEvent;

    bool WreckedRefused(int netId, GameCommand command)
    {
        long id = command switch
        {
            StorageTransferCommand c => c.BuildingId,
            StorageBulkCommand c => c.BuildingId, // 0.49
            MachineTransferCommand c => c.BuildingId,
            MachineRecipeCommand c => c.BuildingId,
            StationCraftCommand c => c.BuildingId,
            StationTakeCommand c => c.BuildingId,
            VillageDepositCommand c => c.BuildingId,
            VillageWithdrawCommand c => c.BuildingId,
            TrainUnitCommand c => c.BuildingId,
            TrainTroopsCommand c => c.BuildingId,
            ResearchCommand c => c.BuildingId,
            HeroWorkCommand { Stop: false } c => c.BuildingId,
            _ => 0,
        };
        if (id == 0) return false;
        var b = Buildings?.Get(id);
        if (!DefenseRules.Wrecked(b)) return false;
        WreckedRefusals++;
        Sink?.Send(netId, new NoticeEvent(string.Format(DefenseRules.TextWreckedRefused, BuildingDatabase.Get(b.Def)?.Name ?? b.Def), true));
        WreckedRefusedEvent?.Invoke(netId, b.Id, command.GetType().Name);
        return true;
    }
}
