using HarmonyLib;
using Pathfinding;
using TinyLib;
using UnityEngine;

namespace TinyWander
{
  /// <summary>
  /// On the avatar: walks it with WASD/arrows over the workers' A* grid, animates it, and keeps the camera on it.
  /// The camera is moved here, not through Manager.cameraFollowOb, because the game's follow mode fades the UI.
  /// </summary>
  internal class Wanderer : MonoBehaviour
  {
    private const float Speed = 2.5f, RunFactor = 1.6f; // world units per second
    private const float CameraSharpness = 8f;           // higher = the camera catches up faster

    private delegate Vector3 ClampFn(Manager m, Vector3 input, out bool adjusted, out float size, float passInSize);
    private static readonly ClampFn ClampCamera = AccessTools.MethodDelegate<ClampFn>(AccessTools.Method(typeof(Manager), "ClampCamera"));
    internal static readonly int Move = Animator.StringToHash("move"); // LittleGuy.AnimParams.Move (private)
    internal static readonly int WateringParam = Animator.StringToHash("watering"); // LittleGuy.AnimParams.Watering
    private const float WateringSeconds = 0.6f;

    private LittleGuy _guy;
    /// <summary>Walked since the last frame (WanderNet sends it).</summary>
    internal bool Moving { get; private set; }
    private bool _cameraPlaced;
    private float _wateringUntil;
    /// <summary>Playing the watering animation (WanderNet sends it).</summary>
    internal bool Watering => Time.unscaledTime < _wateringUntil;

    private void Awake() => _guy = GetComponent<LittleGuy>();

    private void Update()
    {
      var manager = Manager.instance;
      if (manager == null || AstarPath.active == null) return;

      Vector2 input = Vector2.zero;
      // Controls are already off while typing in a menu box or choosing a key in Settings.
      if (!manager.disableFromSearch && !manager.disableInput && !manager.pauseMenuActive)
        input = new Vector2(Axis(TinyWanderMod.WalkLeft, TinyWanderMod.WalkRight), Axis(TinyWanderMod.WalkDown, TinyWanderMod.WalkUp)).normalized;

      Vector3 from = transform.position, pos = from;
      if (input != Vector2.zero)
      {
        // Unscaled: the game's speed button changes Time.timeScale, and walking shouldn't speed up with it.
        float step = Speed * (TinyWanderMod.Run.Held ? RunFactor : 1f) * Time.unscaledDeltaTime;
        // One axis at a time, so walking into a wall at an angle slides along it.
        var x = new Vector3(pos.x + input.x * step, pos.y, pos.z);
        if (Walkable(x)) pos = x;
        var y = new Vector3(pos.x, pos.y + input.y * step, pos.z);
        if (Walkable(y)) pos = y;
        transform.position = pos;
      }

      Moving = pos != from;
      if (_guy != null && _guy.anim != null) _guy.anim.SetBool(Move, Moving);
      if (input.x != 0f && _guy != null) Face(_guy, input.x < 0f); // keep the last facing when only going up/down
      if (_guy != null && _guy.anim != null) _guy.anim.SetBool(WateringParam, Watering && !Moving);
    }

    /// <summary>The workers' watering animation and sound (what LittleGuy.StartAnim does), facing the tile.</summary>
    internal void PlayWatering(Vector3 tileCentre, float seconds = WateringSeconds)
    {
      _wateringUntil = Time.unscaledTime + Mathf.Max(seconds, WateringSeconds);
      if (_guy != null && Mathf.Abs(tileCentre.x - transform.position.x) > 0.3f) Face(_guy, tileCentre.x < transform.position.x);
      if (Manager.audioManagerSet)
      {
        AudioClip[] sounds = Manager.audioManager.wateringSounds;
        if (sounds != null && sounds.Length > 0)
          Manager.audioManager.PlayAudio_SoundEffect(sounds[Random.Range(0, sounds.Length)], 0.3f, "guy_water", gameObject);
      }
    }

    private static float Axis(Control negative, Control positive) => (positive.Held ? 1f : 0f) - (negative.Held ? 1f : 0f);

    /// <summary>Called right after the game's own Manager.CameraMovement (see TinyWanderMod), so we have the last word.</summary>
    internal void PlaceCamera(Manager manager)
    {
      Camera cam = Manager.mainCamera;
      if (cam == null) return;
      Vector3 current = cam.transform.position;
      var target = new Vector3(transform.position.x, transform.position.y, current.z);
      if (_cameraPlaced) target = Vector3.Lerp(current, target, 1f - Mathf.Exp(-CameraSharpness * Time.unscaledDeltaTime));
      _cameraPlaced = true;
      cam.transform.position = ClampCamera(manager, target, out _, out _, -1f);
    }

    /// <summary>What LittleGuy.Flipped does (private there): mirror the body, and antiFlipper keeps name/emotion readable.</summary>
    internal static void Face(LittleGuy guy, bool left)
    {
      var scale = new Vector3(left ? -1f : 1f, 1f, 1f);
      guy.transform.localScale = scale;
      if (guy.antiFlipper != null) guy.antiFlipper.localScale = scale;
    }

    /// <summary>On a walkable node of the grid. GetNearest returns the closest node even far off the grid, hence the distance check.</summary>
    private static bool Walkable(Vector3 p)
    {
      var flat = new Vector3(p.x, p.y, 0f);
      GraphNode node = AstarPath.active.GetNearest(flat, NearestNodeConstraint.None).node;
      if (node == null || !node.Walkable) return false;
      float half = AstarPath.active.data.gridGraph.nodeSize * 0.75f;
      Vector3 c = (Vector3)node.position;
      return Mathf.Abs(c.x - flat.x) <= half && Mathf.Abs(c.y - flat.y) <= half;
    }
  }
}
