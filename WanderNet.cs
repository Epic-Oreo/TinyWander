using System;
using System.Collections.Generic;
using System.Linq;
using TinyLib;
using UnityEngine;

namespace TinyWander
{
  /// <summary>
  /// Step 7: with a multiplayer mod (TinyLib.ModNet), every player sees the others' little guys.
  /// Sends where your spawned little guy is; shows the others' as puppets with their name.
  /// The host's little guy is the farm's starter, which TinyMultiplayer already syncs as a worker, so a
  /// player whose avatar is the starter sends nothing.
  /// </summary>
  internal static class WanderNet
  {
    private const string Channel = "TinyWander/pos";
    private const float SendEvery = 1f / 15, KeepAliveEvery = 1f, ForgetAfter = 3f;
    private const byte FlagMoving = 1, FlagLeft = 2, FlagGone = 4, FlagWatering = 8;
    private const int PayloadLength = 9; // float x, float y, byte flags

    private sealed class Puppet
    {
      public LittleGuy Guy;
      public Vector3 Target;
      public bool Moving, Left, Watering;
      public float LastHeard;
    }

    private static readonly Dictionary<byte, Puppet> Puppets = new Dictionary<byte, Puppet>();
    private static float _nextSend, _lastSendTime;
    private static byte[] _lastSent;
    private static bool _wasSending;
    private static GUIStyle _nameStyle;

    public static void Init() => ModNet.Listen(Channel, OnData);

    /// <summary>Every frame, from TinyWanderMod.OnUpdate.</summary>
    public static void Update()
    {
      if (!ModNet.InSession || !TinyWanderMod.InFarm)
      {
        Clear();
        _wasSending = false;
        return;
      }
      SendLocal();
      MovePuppets();
    }

    /// <summary>Scene change or session over: remove every puppet.</summary>
    public static void Clear()
    {
      foreach (var p in Puppets.Values) if (p.Guy != null) UnityEngine.Object.Destroy(p.Guy.gameObject);
      Puppets.Clear();
    }

    private static void SendLocal()
    {
      Transform avatar = TinyWanderMod.Avatar;
      bool sending = avatar != null && !TinyWanderMod.AvatarIsWorker;
      if (!sending)
      {
        if (_wasSending) ModNet.Send(Channel, Encode(Vector3.zero, FlagGone)); // gone now: remove my puppet at once
        _wasSending = false;
        return;
      }
      _wasSending = true;
      float now = Time.unscaledTime;
      if (now < _nextSend) return;
      byte flags = (byte)((TinyWanderMod.LocalMoving ? FlagMoving : 0) | (avatar.localScale.x < 0f ? FlagLeft : 0)
                          | (TinyWanderMod.Local != null && TinyWanderMod.Local.Watering ? FlagWatering : 0));
      byte[] data = Encode(avatar.position, flags);
      // Only when something changed, plus a keep-alive so others don't forget us and newcomers see us.
      if (_lastSent != null && data.SequenceEqual(_lastSent) && now - _lastSendTime < KeepAliveEvery) return;
      ModNet.Send(Channel, data);
      _lastSent = data;
      _lastSendTime = now;
      _nextSend = now + SendEvery;
    }

    private static byte[] Encode(Vector3 pos, byte flags)
    {
      var data = new byte[PayloadLength];
      Buffer.BlockCopy(BitConverter.GetBytes(pos.x), 0, data, 0, 4);
      Buffer.BlockCopy(BitConverter.GetBytes(pos.y), 0, data, 4, 4);
      data[8] = flags;
      return data;
    }

    /// <summary>From another player: data can be anything, so check it.</summary>
    private static void OnData(byte from, byte[] data)
    {
      if (data == null || data.Length < PayloadLength || !TinyWanderMod.InFarm) return;
      float x = BitConverter.ToSingle(data, 0), y = BitConverter.ToSingle(data, 4);
      byte flags = data[8];
      Puppets.TryGetValue(from, out var puppet);
      if ((flags & FlagGone) != 0 || !IsSane(x) || !IsSane(y))
      {
        if (puppet != null) Remove(from);
        return;
      }
      var pos = new Vector3(x, y, 0f);
      if (puppet == null || puppet.Guy == null)
      {
        LittleGuy guy = TinyWanderMod.NewLittleGuy(pos);
        if (guy == null) return;
        guy.gameObject.name = "TinyWander " + ModNet.NameOf(from);
        puppet = new Puppet { Guy = guy };
        Puppets[from] = puppet;
      }
      puppet.Target = pos;
      puppet.Moving = (flags & FlagMoving) != 0;
      puppet.Left = (flags & FlagLeft) != 0;
      puppet.Watering = (flags & FlagWatering) != 0;
      puppet.LastHeard = Time.unscaledTime;
    }

    /// <summary>Where another player's little guy is, as last heard; null if we don't show one for them.</summary>
    public static Vector3? PositionOf(byte id) =>
      Puppets.TryGetValue(id, out var p) && p.Guy != null ? p.Target : (Vector3?)null;

    /// <summary>Where the other players' little guys are (as last heard).</summary>
    public static IEnumerable<Vector3> PuppetPositions()
    {
      foreach (var p in Puppets.Values) if (p.Guy != null) yield return p.Target;
    }

    private static bool IsSane(float f) => !float.IsNaN(f) && !float.IsInfinity(f) && Math.Abs(f) < 10000f;

    private static void MovePuppets()
    {
      if (Puppets.Count == 0) return;
      var present = new HashSet<byte>(ModNet.OtherPlayers);
      float now = Time.unscaledTime;
      foreach (byte id in Puppets.Keys.ToList())
      {
        var p = Puppets[id];
        if (p.Guy == null || !present.Contains(id) || now - p.LastHeard > ForgetAfter)
        {
          Remove(id);
          continue;
        }
        // Updates come at 15 Hz: ease towards the last one (no walkable check: the sender did that,
        // and a copy that's a little behind on buildings mustn't trap them).
        Transform t = p.Guy.transform;
        t.position = Vector3.Lerp(t.position, p.Target, 1f - Mathf.Exp(-15f * Time.unscaledDeltaTime));
        if (p.Guy.anim != null)
        {
          p.Guy.anim.SetBool(Wanderer.Move, p.Moving);
          p.Guy.anim.SetBool(Wanderer.WateringParam, p.Watering && !p.Moving);
        }
        Wanderer.Face(p.Guy, p.Left);
      }
    }

    private static void Remove(byte id)
    {
      if (Puppets.TryGetValue(id, out var p) && p.Guy != null) UnityEngine.Object.Destroy(p.Guy.gameObject);
      Puppets.Remove(id);
    }

    /// <summary>Each puppet's player name above its head, in their colour. From TinyWanderMod.OnGUI.</summary>
    public static void DrawNames()
    {
      if (!ModNet.InSession || !TinyWanderMod.InFarm || Event.current.type != EventType.Repaint) return;
      Camera cam = Manager.mainCamera;
      if (cam == null) return;
      if (_nameStyle == null) _nameStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
      Color old = GUI.color;
      foreach (var kv in Puppets)
        if (kv.Value.Guy != null) DrawName(cam, kv.Value.Guy.transform, kv.Key);
      // On a joiner the host is the farm's starter guy, moved by TinyMultiplayer's worker sync: not a puppet.
      if (ModNet.IsJoiner && Manager.instance != null)
      {
        LittleGuy host = Manager.instance.littleGuys.FirstOrDefault(g => g != null && g.type == GuyType.Starter);
        if (host != null) DrawName(cam, host.transform, 0);
      }
      GUI.color = old;
    }

    private static void DrawName(Camera cam, Transform guy, byte id)
    {
      Vector3 screen = cam.WorldToScreenPoint(guy.position + Vector3.up * 1.1f);
      if (screen.z < 0f) return;
      GUI.color = ModNet.ColorOf(id);
      GUI.Label(new Rect(screen.x - 80f, Screen.height - screen.y - 12f, 160f, 24f), ModNet.NameOf(id), _nameStyle);
    }
  }
}
