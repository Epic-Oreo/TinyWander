using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MelonLoader;
using Pathfinding;
using TinyLib;
using TinyLib.UI;
using UnityEngine;

namespace TinyWander
{
  /// <summary>
  /// You are a little guy on the farm (plan: notes/tinywander.md in the TinyT workspace): in a loaded farm you control the farm's starter
  /// guy (a joiner in TinyMultiplayer gets a spawned copy instead), WASD/arrows walk it and the camera
  /// stays on it. /wander (or the menu) turns it off, for testing, and gives the starter its jobs back.
  /// </summary>
  public class TinyWanderMod : MelonMod
  {
    internal static MelonLogger.Instance Log;
    private static GameObject _avatar;
    private static Wanderer _wanderer;
    private static LittleGuy _taken;           // the farm's starter guy while we control it; null for a spawned copy
    private static string _takenTag;
    private static List<MonoBehaviour> _switchedOff = new List<MonoBehaviour>();
    private static bool _enabled = true; // this run only
    private static bool _spawnFailed;    // don't retry (and re-log) every frame; reset on scene change

    private static readonly AccessTools.FieldRef<Manager, List<LittleGuy>> JoblessGuys = AccessTools.FieldRefAccess<Manager, List<LittleGuy>>("joblessGuys");

    // SaveManager.currentSaveSlotSelected before a slot is picked; the main menu has a farm behind it too.
    private const int NoSlot = 999;

    // Rebindable in Settings → Controls (TinyLib.Controls) or UserData/TinyLib/Controls.cfg.
    internal static Control WalkUp, WalkDown, WalkLeft, WalkRight, Run, Water, Plant;

    public static bool Wandering => _avatar != null;
    internal static Transform Avatar => _avatar != null ? _avatar.transform : null;
    /// <summary>You are the farm's starter guy: TinyMultiplayer's worker sync already shows you to the others.</summary>
    internal static bool AvatarIsWorker => _taken != null;
    internal static bool LocalMoving => _wanderer != null && _wanderer.Moving;
    internal static Wanderer Local => _wanderer;
    internal static bool InFarm => Manager.instance != null && Manager.instance.Started && SaveManager.instance != null && SaveManager.instance.CurrentSaveSlot != NoSlot;

    public override void OnInitializeMelon()
    {
      Log = LoggerInstance;
      WalkUp = Controls.Register("TinyWander", "WalkUp", "Walk up", KeyCode.W, KeyCode.UpArrow);
      WalkDown = Controls.Register("TinyWander", "WalkDown", "Walk down", KeyCode.S, KeyCode.DownArrow);
      WalkLeft = Controls.Register("TinyWander", "WalkLeft", "Walk left", KeyCode.A, KeyCode.LeftArrow);
      WalkRight = Controls.Register("TinyWander", "WalkRight", "Walk right", KeyCode.D, KeyCode.RightArrow);
      Run = Controls.Register("TinyWander", "Run", "Run (hold)", KeyCode.LeftShift, KeyCode.RightShift);
      Water = Controls.Register("TinyWander", "Water", "Water", KeyCode.T, description: "Hold on a tile in reach to water it (or hold and sweep the mouse).");
      Plant = Controls.Register("TinyWander", "Plant", "Plant / harvest", KeyCode.Space, description: "Hold on a placed seed or a ripe plant (under you, or hovered in reach) to plant or harvest it.");
      CheckGameAccess();
      WanderNet.Init();
      Watering.Init();
      Chores.Init();
      Guide.Register();
      TinyUI.AddMenuSection("TinyWander", () =>
      {
        if (GUILayout.Button(_enabled ? "Turn walking off" : "Turn walking on")) SetEnabled(!_enabled);
      });
      Commands.Register(new Commands.Command
      {
        Name = "wander", Usage = "[on|off]",
        Description = "Turns walking around as a little guy on or off (it's on by default).",
        Run = ctx =>
        {
          string a = ctx.Arg(0);
          SetEnabled(a == "on" || (a != "off" && !_enabled));
          ctx.Reply(_enabled ? "Walking is on." : "Walking is off: your little guy works again and the camera is the game's.");
        },
      });
    }

    /// <summary>
    /// The private game fields and methods we reach by name are looked up in these classes' static
    /// initializers. Run them now, so a name or type that doesn't match this game version is one clear
    /// error at load instead of a TypeInitializationException every frame (as happened with currentHighlightPos).
    /// </summary>
    private static void CheckGameAccess()
    {
      foreach (var type in new[] { typeof(Reach), typeof(Wanderer), typeof(TinyWanderMod), typeof(Chores) })
      {
        try { System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(type.TypeHandle); }
        catch (System.Exception e)
        {
          System.Exception inner = e.InnerException ?? e;
          Log.Error($"{type.Name} can't reach part of the game (wrong game version?): {Commands.Describe(inner.InnerException ?? inner)}");
        }
      }
    }

    public override void OnUpdate()
    {
      // A joiner plays a copy of the host's farm, where the host is the starter guy.
      if (_enabled && !Wandering && !_spawnFailed && InFarm && AstarPath.active != null)
        _spawnFailed = !(!ModNet.IsJoiner && TakeStarter() || SpawnCopy());
      if (_taken != null)
      {
        // Again every frame: an animation event or a game call could finish a "task" on it, and the
        // task assigner would then hand it jobs.
        _taken.doingTask = true;
        _taken.doingCancellableTask = false;
      }
      Watering.Update();
      Chores.Update();
      WanderNet.Update();
    }

    public override void OnGUI()
    {
      WanderNet.DrawNames();
      HoldTimer.Draw(Mathf.Max(Chores.Timer.Progress, Watering.Timer.Progress));
    }

    public override void OnSceneWasUnloaded(int buildIndex, string sceneName)
    {
      Release();
      WanderNet.Clear();
      _spawnFailed = false;
    }

    private static void SetEnabled(bool on)
    {
      _enabled = on;
      _spawnFailed = false;
      if (!on) Release(); // on: OnUpdate takes control again
    }

    /// <summary>
    /// Play as the farm's starter guy. It stays in Manager.littleGuys at its index, so it's saved with the farm
    /// and TinyMultiplayer syncs it to joiners as a worker. doingTask (not saved) keeps the game's task
    /// assigner from giving it jobs; its job toggles, which are saved, are left alone.
    /// </summary>
    private static bool TakeStarter()
    {
      var manager = Manager.instance;
      LittleGuy guy = manager.littleGuys.FirstOrDefault(g => g != null && g.type == GuyType.Starter);
      if (guy == null) return false; // falls back to a spawned copy

      guy.CancelTask(); // drops what it carries and frees what it had reserved
      guy.doingTask = true;
      guy.doingCancellableTask = false;
      JoblessGuys(manager)?.Remove(guy);
      _taken = guy;
      _takenTag = guy.gameObject.tag;
      TakeControl(guy);
      Log.Msg($"You're {guy.playerSetName}. WASD/arrows to walk, Shift to run.");
      return true;
    }

    /// <summary>A joiner's copy (the host plays the starter) or a farm without one: a new little guy that is never in littleGuys.</summary>
    private static bool SpawnCopy()
    {
      Vector3 cam = Manager.mainCamera != null ? Manager.mainCamera.transform.position : Vector3.zero;
      GraphNode start = AstarPath.active.GetNearest(new Vector3(cam.x, cam.y, 0f), NearestNodeConstraint.Walkable).node;
      if (start == null)
      {
        Log.Warning("Nowhere walkable to stand; no avatar this farm.");
        return false;
      }
      LittleGuy guy = NewLittleGuy((Vector3)start.position);
      if (guy == null) return false;
      guy.gameObject.name = "TinyWander avatar";
      TakeControl(guy);
      Log.Msg("You're on the farm. WASD/arrows to walk, Shift to run.");
      return true;
    }

    /// <summary>
    /// A new little guy from the person creator's prefab (TinyUtility's spawn uses it too), with its worker
    /// code off and never in Manager.littleGuys. Null (logged) if the prefab can't be found.
    /// </summary>
    internal static LittleGuy NewLittleGuy(Vector3 position)
    {
      GameObject prefab = Resources.FindObjectsOfTypeAll<PersonCreator>()
        .Select(p => p != null ? p.littleGuyPrefab : null)
        .FirstOrDefault(p => p != null);
      if (prefab == null)
      {
        Log.Warning("Couldn't find the little guy prefab.");
        return null;
      }
      GameObject go = Object.Instantiate(prefab, position, Quaternion.identity);
      go.SetActive(true);
      var guy = go.GetComponent<LittleGuy>();
      SwitchOffWorker(guy, null);
      return guy;
    }

    /// <summary>
    /// Turns a little guy into a puppet: its own Update/FixedUpdate (jobs, pathing) off, but the component
    /// stays so its Animator's events (FootStepPlay...) still have a receiver; for a new one this is before
    /// its Start runs. Tag "Guy" would let the game's click handling pick it up as a worker.
    /// </summary>
    internal static void SwitchOffWorker(LittleGuy guy, List<MonoBehaviour> switchedOff)
    {
      guy.gameObject.tag = "Untagged";
      guy.enabled = false;
      foreach (var mb in guy.GetComponents<MonoBehaviour>())
        if (mb.enabled && mb.GetType().Namespace == "Pathfinding")
        {
          mb.enabled = false;
          switchedOff?.Add(mb);
        }
    }

    private static void TakeControl(LittleGuy guy)
    {
      _avatar = guy.gameObject;
      _switchedOff.Clear();
      SwitchOffWorker(guy, _switchedOff);
      if (_switchedOff.Count > 0) Log.Msg("Switched off on the avatar: " + string.Join(", ", _switchedOff.Select(m => m.GetType().Name))); // open question in notes/tinywander.md
      _wanderer = _avatar.AddComponent<Wanderer>();
    }

    /// <summary>Gives the starter back to the game as a worker, or removes a spawned copy.</summary>
    private static void Release()
    {
      if (_taken != null)
      {
        if (_wanderer != null) Object.Destroy(_wanderer);
        foreach (var mb in _switchedOff) if (mb != null) mb.enabled = true;
        _taken.gameObject.tag = _takenTag;
        if (_taken.anim != null) _taken.anim.SetBool(Animator.StringToHash("move"), false);
        _taken.doingTask = false;
        _taken.enabled = true;
      }
      else if (_avatar != null) Object.Destroy(_avatar);
      _switchedOff.Clear();
      _taken = null;
      _avatar = null;
      _wanderer = null;
    }

    /// <summary>While wandering, WASD/arrows walk the avatar instead of panning the camera.</summary>
    [HarmonyPatch(typeof(Manager.InputHelper), nameof(Manager.InputHelper.GetAxisRawRescaled))]
    private static class BlockCameraKeys
    {
      private static bool Prefix(string axisName, ref float __result)
      {
        if (!Wandering || (axisName != "Horizontal" && axisName != "Vertical")) return true;
        __result = 0f;
        return false;
      }
    }

    /// <summary>After the game moves the camera (pans, zoom clamps), put it back on the avatar.</summary>
    [HarmonyPatch(typeof(Manager), "CameraMovement")]
    private static class CameraOnAvatar
    {
      private static readonly AccessTools.FieldRef<Manager, bool> WaitCamMove = AccessTools.FieldRefAccess<Manager, bool>("waitCamMove");

      private static void Postfix(Manager __instance)
      {
        // The game's own camera moves (unlock reveals) win while they run.
        if (_wanderer == null || ProgressUnlockManager.progressUnlockActive || WaitCamMove(__instance)) return;
        _wanderer.PlaceCamera(__instance);
      }
    }
  }
}
