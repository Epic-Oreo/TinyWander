using HarmonyLib;
using UnityEngine;

namespace TinyWander
{
  /// <summary>
  /// Step 5: you work the farm with the mouse as before, but only within reach of the avatar: a square of
  /// tiles around the one you stand on.
  /// Every farm action (planting, harvesting, grabbing, buildings, fishing, buying land) reads
  /// Manager.mousePos, so out of reach we move that to the game's own "outside the map" spot: no tile is
  /// hovered, the highlighter fades and clicks hit nothing. Menus use screen positions, so they still work.
  /// Actions in reach go through the game's normal code, so TinyMultiplayer's action hooks still see them.
  /// </summary>
  [HarmonyPatch]
  internal static class Reach
  {
    /// <summary>Tiles you can reach in each direction from the tile you stand on (2: a 5×5 square).</summary>
    public const int Tiles = 2;

    private static readonly AccessTools.FieldRef<Manager, Vector3Int> AreaStart = AccessTools.FieldRefAccess<Manager, Vector3Int>("ap_startPos");
    private static readonly AccessTools.FieldRef<Manager, Vector3Int> AreaEnd = AccessTools.FieldRefAccess<Manager, Vector3Int>("ap_endPos");
    private static readonly System.Action<Manager> RedrawArea = AccessTools.MethodDelegate<System.Action<Manager>>(AccessTools.Method(typeof(Manager), "AP_SetMarkedArea"));
    private static readonly AccessTools.FieldRef<CursorHandler, Transform> CursorTransform = AccessTools.FieldRefAccess<CursorHandler, Transform>("cursor");

    /// <summary>Where the mouse really is on the farm (Manager.mousePos before we move it).</summary>
    public static Vector3 RealMousePos { get; private set; }
    public static bool OutOfReach { get; private set; }

    [HarmonyPostfix, HarmonyPatch(typeof(Manager), nameof(Manager.Update_MouseSetterPart1))]
    private static void LimitMouse(Manager __instance)
    {
      RealMousePos = __instance.mousePos;
      Transform avatar = TinyWanderMod.Avatar;
      // The auto seeder's area editor picks tiles across the farm: leave it alone.
      if (avatar == null || __instance.farmTilemap == null || __instance.autoSeederEditActive)
      {
        OutOfReach = false;
        return;
      }

      Vector3Int cell = __instance.farmTilemap.WorldToCell(RealMousePos);
      Vector3 tile = cell + new Vector3(0.5f, 0.5f, 0f);
      bool wasOut = OutOfReach;
      OutOfReach = !InReach(__instance, cell, avatar);
      ClampArea(__instance);
      if (OutOfReach)
      {
        Vector2Int outside = Manager.outsideTheMapBase;
        __instance.mousePos = new Vector3(outside.x + 0.5f, outside.y + 0.5f, 0f);
      }
      else if (wasOut)
        __instance.currentHighlightPos = tile; // don't let the highlighter fly in from (-999, -999)
    }

    /// <summary>Host check on a joiner's request: is the cell in reach of where their little guy is here? One tile of slack, as it may lag a few frames.</summary>
    public static bool InReachOf(Manager m, byte player, Vector3Int cell)
    {
      Vector3? at = WanderNet.PositionOf(player);
      if (at == null) return false;
      Vector3Int g = m.farmTilemap.WorldToCell(at.Value);
      return Mathf.Abs(cell.x - g.x) <= Tiles + 1 && Mathf.Abs(cell.y - g.y) <= Tiles + 1;
    }

    private static bool InReach(Manager m, Vector3Int cell, Transform avatar)
    {
      Vector3Int at = m.farmTilemap.WorldToCell(avatar.position);
      return Mathf.Abs(cell.x - at.x) <= Tiles && Mathf.Abs(cell.y - at.y) <= Tiles;
    }

    /// <summary>
    /// Area planting/marking (drag a rectangle, then confirm) uses every tile between ap_startPos and ap_endPos,
    /// not the hovered tile, so keep both corners inside your reach square; the whole rectangle is then in reach.
    /// Every frame (you may walk while dragging or before confirming), and again right before a confirm.
    /// </summary>
    private static void ClampArea(Manager m)
    {
      Transform avatar = TinyWanderMod.Avatar;
      if (avatar == null || m.farmTilemap == null || m.autoSeederEditActive || !(m.ap_startedDrag || m.ap_waitingForConfirm)) return;
      Vector3Int at = m.farmTilemap.WorldToCell(avatar.position);
      Vector3Int start = Clamp(AreaStart(m), at), end = Clamp(AreaEnd(m), at);
      if (start == AreaStart(m) && end == AreaEnd(m)) return;
      AreaStart(m) = start;
      AreaEnd(m) = end;
      RedrawArea(m); // the marked rectangle on screen
    }

    private static Vector3Int Clamp(Vector3Int c, Vector3Int at) =>
      new Vector3Int(Mathf.Clamp(c.x, at.x - Tiles, at.x + Tiles), Mathf.Clamp(c.y, at.y - Tiles, at.y + Tiles), c.z);

    // First: TinyMultiplayer's prefix on a joiner sends the rectangle to the host and skips the original.
    [HarmonyPrefix, HarmonyPriority(Priority.First), HarmonyPatch(typeof(Manager), nameof(Manager.AP_ConfirmPlant))]
    private static void BeforeConfirmPlant(Manager __instance) => ClampArea(__instance);

    [HarmonyPrefix, HarmonyPriority(Priority.First), HarmonyPatch(typeof(Manager), "AP_MarkPlantsForHarvest")]
    private static void BeforeMarkHarvest(Manager __instance) => ClampArea(__instance);

    /// <summary>The game draws its cursor at Manager.mousePos; keep it on the real mouse.</summary>
    [HarmonyPostfix, HarmonyPatch(typeof(CursorHandler), "Update")]
    private static void KeepCursor(CursorHandler __instance)
    {
      if (!OutOfReach) return;
      Transform cursor = CursorTransform(__instance);
      if (cursor != null) cursor.position = RealMousePos;
    }
  }
}
