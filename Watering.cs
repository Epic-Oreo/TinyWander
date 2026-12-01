using System;
using TinyLib;
using UnityEngine;

namespace TinyWander
{
  /// <summary>
  /// The base game has no player watering: only workers (TasksToAccomplish.Water), rain and sprinklers call
  /// Manager.WaterTile. You don't take jobs, so with no other workers nothing got watered. T (hold on a tile until the bar fills,
  /// or hold and sweep the mouse; rebindable, TinyWanderMod.Water) waters the tile under the mouse if it's in reach.
  /// shortcut: the can never runs dry (workers refill at the shore every 30 uses); add that if it's too easy.
  /// On a joiner's copy the host decides, so the request goes to the host over ModNet; the host checks it
  /// against where that player's little guy is and waters with the game's own WaterTile, which the farm
  /// sync then shows to everyone.
  /// </summary>
  internal static class Watering
  {
    private const string Channel = "TinyWander/water";
    private const float Seconds = 0.5f; // per tile, like the sickle's hold (1 s)
    internal static readonly HoldTimer Timer = new HoldTimer();

    public static void Init() => ModNet.Listen(Channel, OnRequest);

    /// <summary>Every frame, from TinyWanderMod.OnUpdate.</summary>
    public static void Update()
    {
      var m = Manager.instance;
      Wanderer me = TinyWanderMod.Local;
      if (m == null || me == null || m.farmTilemap == null || !TinyWanderMod.Water.Held // off while typing or choosing a key
          || m.disableFromSearch || m.disableInput || m.pauseMenuActive || Reach.OutOfReach)
      {
        Timer.Reset();
        return;
      }
      Vector3Int cell = m.farmTilemap.WorldToCell(Reach.RealMousePos);
      if (!Waterable(m, cell)) { Timer.Reset(); return; }

      bool done = Timer.Tick(cell, Seconds, out bool started);
      if (started) me.PlayWatering(cell + new Vector3(0.5f, 0.5f, 0f), Seconds);
      if (!done) return;
      if (ModNet.IsJoiner)
      {
        var data = new byte[8];
        Buffer.BlockCopy(BitConverter.GetBytes(cell.x), 0, data, 0, 4);
        Buffer.BlockCopy(BitConverter.GetBytes(cell.y), 0, data, 4, 4);
        ModNet.Send(Channel, data);
      }
      else m.WaterTile((Vector2Int)cell);
    }

    /// <summary>What WaterTile itself accepts, so we don't play the animation at nothing.</summary>
    private static bool Waterable(Manager m, Vector3Int cell)
    {
      var tile = m.GetFarmTileAt(cell.x, cell.y);
      return tile != null && tile.isDirt && !tile.isWaterTile && m.farmTilemap.GetTile(cell) != m.farm_Empty;
    }

    /// <summary>Host only: a joiner wants a tile watered. Data from other players can be anything, so check it.</summary>
    private static void OnRequest(byte from, byte[] data)
    {
      var m = Manager.instance;
      if (ModNet.IsJoiner || m == null || m.farmTilemap == null || data == null || data.Length < 8 || !TinyWanderMod.InFarm) return;
      var cell = new Vector3Int(BitConverter.ToInt32(data, 0), BitConverter.ToInt32(data, 4), 0);
      // Their little guy here may lag a few frames behind theirs: one tile of slack.
      if (Reach.InReachOf(m, from, cell)) m.WaterTile((Vector2Int)cell);
    }
  }
}
