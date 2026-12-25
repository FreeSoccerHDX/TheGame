using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.50: the drones are a class of their own (DroneFleet); this is the only place where they and the rest of the rules meet.
public sealed partial class GameAuthority
{
    DroneFleet _drones;
    public DroneFleet Drones => _drones ??= new DroneFleet(new DroneHost(this));

    void RegisterDrones46() => RegisterPowerWish(DroneRules.Port, (a, b) => a.Drones.WantsPower(b));

    void TickDrones46(double dt)
    {
        if (Buildings != null && Village != null) Drones.Tick(dt);
    }

    sealed class DroneHost : IDroneHost
    {
        readonly GameAuthority _a;
        public DroneHost(GameAuthority a) => _a = a;

        public BuildingStore Buildings => _a.Buildings;
        public double JobTime => _a.JobTime;

        public void KeepJobTime(double dt)
        {
            if (_a.Units.Count == 0) _a.JobTime += dt; // without workers nobody counts it (TickUnits), and the job board would never be renewed
        }

        public bool FarFromPlayers(double x, double z, double radius) => _a.FarSimEnabled && !_a.NearAnyPlayer(x, z, radius);
        public void Broadcast(GameEvent e) => _a.Sink?.Broadcast(e);
        public bool HasPower(Building b) => _a.HasRequiredPower(b);
        public double Modifier(int team, string key) => _a.Modifier(team, key);
        public JobBoard BoardOf(int team) => _a.BoardOf(team);
        public bool IsStore(Building b) => _a.DropOffCheck(b);
        public int Free(int team, string item, bool fresh) => _a.FreeOf(team, item, fresh);
        public int InputNeed(Building b, string item) => _a.InputNeed(b, item);
        public bool Wants(Building b, string item) => UpgradeRunning(b) && UpgradeSupplyRules.InTransit(b, item) > 0 || _a.InputNeed(b, item) > 0;

        public int TakeFromStock(int team, Building receiver, string item, int max)
        {
            if (StorageKey(item).Key != item) return 0;
            max = Math.Min(max, _a.StockFor(receiver, item));
            int got = max > 0 ? _a.Village.Take(team, item, max) : 0;
            if (got > 0) _a.SyncVillage(team, item);
            return got;
        }

        public int TakeFromBuilding(Building b, string item, int max) => _a.ExtractFrom(b, i => i == item, max).Count;
        public int TakeFromPile(long pile, string item, int max) => _a.Piles.Get(pile) is { } p ? _a.RemoveFromPile(p, item, max) : 0;
        public int TakeUpgradeMaterial(Building b, string item, int max) => UpgradeFetch(b, item) ? _a.TakeUpgradeMaterial(b, item, max) : 0;

        public int Give(Building b, string item, int count)
        {
            int put = _a.DeliverUpgradeMaterial(b, item, count);
            return put < count ? put + _a.InsertInto(b, item, count - put) : put;
        }

        public int Deposit(int team, string item, int count) => _a.Deposit(team, item, count);

        public void DropPile(double x, double z, IReadOnlyCollection<ItemStack> goods)
        {
            if (_a.Piles != null) _a.DropGoods(x, z, goods);
        }

        public bool CanBuild(Building b) =>
            _a.SiteCheck(b) || b.Construction == null && !DemolishRules.Running(b) && (_a.RepairJobOpen(b) || _a.UpgradeJobOpen(b));

        public bool Work(Building b, double seconds) =>
            _a.SiteCheck(b) ? _a.BuildWork(b.Id, seconds) : _a.UpgradeFirst(b) ? _a.AddUpgradeWork(b, seconds) : _a.RepairWork(b, seconds) != 0;
    }

    /// <summary>Takes items out of a pile (gone when empty); returns how many (also TakeFromPile of the workers).</summary>
    int RemoveFromPile(ItemPile pile, string item, int max)
    {
        var entry = pile.Items?.FirstOrDefault(e => e != null && e.Count > 0 && e.Item == item);
        int n = entry == null ? 0 : Math.Min(entry.Count, max);
        if (n <= 0) return 0;
        var rest = pile.Clone();
        rest.Items = pile.Items.Where(e => e != null).Select(e => new SlotData { Slot = e.Slot, Item = e.Item, Count = e.Count, Wear = e.Wear }).ToList();
        rest.Items.First(e => e.Item == item && e.Count > 0).Count -= n;
        rest.Items.RemoveAll(e => e.Count <= 0);
        if (rest.Items.Count == 0)
        {
            Piles.Remove(pile.Id);
            Sink?.Broadcast(new PileRemovedEvent(pile.Id));
        }
        else if (Piles.Upsert(rest) is { } stored) Sink?.Broadcast(new PileUpsertEvent(stored.Clone(), 0));
        return n;
    }
}
