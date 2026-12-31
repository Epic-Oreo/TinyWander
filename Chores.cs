using System;
using System.Collections.Generic;
using TinyLib;
using UnityEngine;

namespace TinyWander
{
  /// <summary>
  /// Jobs the base game leaves to workers, which never happen when you're the only little guy (you don't
  /// take jobs). Watering is in Watering.cs. The farm changes on the host (or single player) only: a
  /// joiner's copy shows what the host's farm does, so a joiner's Space hold ends in a request to the host.
  /// </summary>
  internal static class Chores
  {
    private const float PickupRadius = 0.7f; // world units from the little guy's feet

    private static readonly List<Manager.CarryItem> Found = new List<Manager.CarryItem>();
    private static readonly List<LittleGuy.ItemHeld> Held = new List<LittleGuy.ItemHeld>();

    // Hold times, like the game's sickle (1 s to cut a plant by hand).
    private const float PlantSeconds = 0.5f, HarvestSeconds = 1f;
    private const string Channel = "TinyWander/chore";
    internal static readonly HoldTimer Timer = new HoldTimer();

    public static void Init() => ModNet.Listen(Channel, OnRequest);

    /// <summary>Host only: a joiner finished holding Space on a cell. Data from other players can be anything, so check it.</summary>
    private static void OnRequest(byte from, byte[] data)
    {
      var m = Manager.instance;
      if (ModNet.IsJoiner || m == null || m.farmTilemap == null || data == null || data.Length < 8 || !TinyWanderMod.InFarm) return;
      var cell = new Vector3Int(BitConverter.ToInt32(data, 0), BitConverter.ToInt32(data, 4), 0);
      if (Reach.InReachOf(m, from, cell)) DoChore(m, m.GetFarmTileAt(cell.x, cell.y));
    }

    /// <summary>
    /// Every frame. Harvests drop items on the ground for workers to carry to storage. Walk over them to pick
    /// them up: the same Manager.AddItems a worker's delivery to storage uses, then the object goes back to
    /// the game's item pool. Every player's little guy collects, joiners' ones (where the host shows them)
    /// included, into the shared inventory. Holding Space (TinyWanderMod.Plant) plants or harvests: see Hold.
    /// </summary>
    public static void Update()
    {
      var m = Manager.instance;
      if (m == null || !TinyWanderMod.InFarm) { Timer.Reset(); return; }
      Hold(m);
      if (ModNet.IsJoiner) return; // the host does it, also for its friends while its own little guy is off (/wander off)
      Transform me = TinyWanderMod.Avatar;
      if (me != null && CollectNear(m, me.position) > 0 && Manager.audioManagerSet)
        Manager.audioManager.PlayAudio_SoundEffect(Manager.audioManager.pickupItemsSound, 1f, "guy_pickup", me.gameObject);
      foreach (Vector3 other in WanderNet.PuppetPositions()) CollectNear(m, other);
    }

    /// <summary>
    /// Placing a seed (click, area planting, a joiner's action) only puts a seed object down; in the base game a
    /// worker's Plant task then walks over and calls PlantSeed, and a Harvest task calls HarvestPlant. You do
    /// both: hold Space on the tile you stand on, or else the hovered tile in reach (trees block walking), until
    /// the bar fills. Joiners time it themselves and then ask the host, which does it with the game's own calls.
    /// </summary>
    private static void Hold(Manager m)
    {
      Transform me = TinyWanderMod.Avatar;
      if (me == null || m.farmTilemap == null || !TinyWanderMod.Plant.Held || m.disableFromSearch || m.disableInput || m.pauseMenuActive)
      {
        Timer.Reset();
        return;
      }
      Vector3Int cell = m.farmTilemap.WorldToCell(me.position);
      var tile = m.GetFarmTileAt(cell.x, cell.y);
      if (!HasChore(m, tile) && !Reach.OutOfReach)
      {
        cell = m.farmTilemap.WorldToCell(Reach.RealMousePos);
        tile = m.GetFarmTileAt(cell.x, cell.y);
      }
      if (!HasChore(m, tile)) { Timer.Reset(); return; }

      bool seed = m.HasUnplantedSeedCheck(tile);
      // The sickle shakes the plant every frame it's held.
      if (!seed && tile.objectRef != null) m.HitPlant(tile.objectRef.transform, null, SettingsHolder.Particles, quickShake: false, forceShakeByHand: true);
      if (!Timer.Tick(cell, seed ? PlantSeconds : HarvestSeconds, out _)) return;
      if (!ModNet.IsJoiner) { DoChore(m, tile); return; }
      var data = new byte[8];
      Buffer.BlockCopy(BitConverter.GetBytes(cell.x), 0, data, 0, 4);
      Buffer.BlockCopy(BitConverter.GetBytes(cell.y), 0, data, 4, 4);
      ModNet.Send(Channel, data);
    }

    /// <summary>A placed seed to plant, or a ripe plant (what the sickle harvests without cutting it down).</summary>
    private static bool HasChore(Manager m, Manager.FarmTileData tile) =>
      tile != null && !tile.currentlyTargeted && (m.HasUnplantedSeedCheck(tile) || Ripe(tile));

    private static bool Ripe(Manager.FarmTileData tile) =>
      tile.isPlanted && tile.cropData != null && (tile.cropData.producer ? tile.isProducable : tile.isHarvestable);

    private static void DoChore(Manager m, Manager.FarmTileData tile)
    {
      if (!HasChore(m, tile)) return; // a worker or another player got there first
      if (m.HasUnplantedSeedCheck(tile)) m.PlantSeed(tile.tilePos, tile);
      else m.HarvestPlant(tile.tilePos, null, tile);
    }

    private static int CollectNear(Manager m, Vector3 at)
    {
      Found.Clear();
      foreach (var c in m.itemsToCarry)
      {
        // Tag Carry: landed (BounceItem sets it last) and no worker has claimed it (SetTask clears it).
        if (c == null || c.obToCarry == null || ((Vector2)(c.transRef.position - at)).sqrMagnitude > PickupRadius * PickupRadius) continue;
        if (c.obToCarry.activeInHierarchy && c.obToCarry.CompareTag(Manager.tag_Carry)) Found.Add(c);
      }
      if (Found.Count == 0) return 0;

      Held.Clear();
      foreach (var c in Found)
      {
        var r = c.obToCarry.GetComponent<ItemRef>();
        if (r == null || r.itemRef == null) continue;
        m.RemoveCarryItem(c);
        Held.Add(new LittleGuy.ItemHeld { itemRefComp = r, item = r.itemRef, obRef = c.obToCarry });
      }
      m.AddItems(Held);
      foreach (var h in Held)
      {
        if (h.itemRefComp.trackedItemForRelease != null) ItemTracker.ReleaseItem(h.itemRefComp.trackedItemForRelease);
        else UnityEngine.Object.Destroy(h.obRef);
      }
      return Held.Count;
    }
  }
}

namespace TinyWander
{
  /// <summary>Hold a key on one tile for some seconds (the sickle's hold-to-harvest). Moving to another tile starts over.</summary>
  internal sealed class HoldTimer
  {
    private static readonly Vector3Int None = new Vector3Int(int.MinValue, 0, 0);
    private Vector3Int _cell = None;
    private float _held;

    /// <summary>0 to 1 while holding, for the bar over your head.</summary>
    public float Progress { get; private set; }

    /// <summary>True on the frame the hold on this cell completes; then nothing more on it until the cell changes or Reset.</summary>
    public bool Tick(Vector3Int cell, float seconds, out bool started)
    {
      started = cell != _cell;
      if (started) { _cell = cell; _held = 0f; }
      if (_held < 0f) return false; // already done here
      _held += Time.unscaledDeltaTime; // unscaled like walking: the game's speed button doesn't change it
      Progress = Mathf.Clamp01(_held / seconds);
      if (_held < seconds) return false;
      _held = -1f;
      Progress = 0f;
      return true;
    }

    public void Reset()
    {
      _cell = None;
      Progress = 0f;
    }

    private static GUIStyle _white;

    /// <summary>The fill bar over the little guy's head. From TinyWanderMod.OnGUI.</summary>
    public static void Draw(float progress)
    {
      Transform me = TinyWanderMod.Avatar;
      Camera cam = Manager.mainCamera;
      if (progress <= 0f || me == null || cam == null || Event.current.type != EventType.Repaint) return;
      Vector3 s = cam.WorldToScreenPoint(me.position + Vector3.up * 1.3f);
      if (s.z < 0f) return;
      var r = new Rect(s.x - 20f, Screen.height - s.y, 40f, 6f);
      Color old = GUI.color;
      GUI.color = new Color(0f, 0f, 0f, 0.6f);
      // GUI.DrawTexture throws here (stripped from the game's CoreModule): draw a white style background, tinted.
      if (_white == null) _white = new GUIStyle { normal = { background = Texture2D.whiteTexture } };
      _white.Draw(r, false, false, false, false);
      GUI.color = new Color(0.55f, 0.85f, 0.35f);
      _white.Draw(new Rect(r.x + 1f, r.y + 1f, (r.width - 2f) * progress, r.height - 2f), false, false, false, false);
      GUI.color = old;
    }
  }
}
