using Dalamud.Bindings.ImGui;
using ECommons;
using ECommons.Configuration;
using ECommons.DalamudServices;
using ECommons.GameFunctions;
using ECommons.ImGuiMethods;
using Splatoon;
using Splatoon.Serializables;
using Splatoon.SplatoonScripting;
using System;
using System.Collections.Generic;
using System.Numerics;

namespace SplatoonScriptsOfficial.Duties.Endwalker.The_Omega_Protocol;

/// <summary>
/// TOP P6 Unlimited Wave Cannon 1 and 2, NAUR strat (same rule for both).
/// Four exaflares start at the wall one after another. Your direction is the marker next to the FIRST
/// exaflare, away from the SECOND. Bait the first puddle in the middle, go towards that marker, then rotate
/// along the wall towards the first exaflare (CW or CCW) for the remaining baits.
/// Draws a red line from you to that marker and an arrow for the rotation. Display only.
/// </summary>
public class P6_UWC1_NAUR : SplatoonScript
{
    public override HashSet<uint>? ValidTerritories { get; } = [1122];
    public override Metadata? Metadata => new(2, "NAUR UWC direction");

    private const uint CastExaflare = 31661; // each Unlimited Wave Cannon exaflare starts with this cast
    private const float SequenceGapSeconds = 15f; // casts further apart than this belong to a new Unlimited Wave Cannon

    // NAUR 3rdRing waymarks, clockwise from North (compass 0, 45, ... 315).
    private static readonly string[] MarkerLabels = ["A", "1", "B", "2", "C", "3", "D", "4"];
    private static readonly Vector2[] MarkerSpots =
    [
        new(100f, 86.37f), new(109.58f, 90.42f), new(113.63f, 100f), new(109.58f, 109.58f),
        new(100f, 113.63f), new(90.42f, 109.58f), new(86.37f, 100f), new(90.42f, 90.42f),
    ];
    private static readonly Vector2 Center = new(100f, 100f);

    private readonly List<int> _exaDirections = []; // snapped 0-7, in order of appearance
    private DateTime _firstExaTime = DateTime.MinValue;
    private DateTime _lastExaTime = DateTime.MinValue;
    private int _sequence; // which Unlimited Wave Cannon of the pull (debug only)

    private Config C => Controller.GetConfig<Config>();

    public override void OnSetup()
    {
        Controller.RegisterElementFromCode("Target", "{\"Name\":\"Target\",\"Enabled\":false,\"radius\":0.8,\"color\":4278190335,\"thicc\":6.0,\"tether\":true,\"overlayVOffset\":2.0,\"overlayFScale\":1.5,\"overlayBGColor\":4278190080,\"overlayTextColor\":4294967295}");
        Controller.RegisterElementFromCode("Rotate", "{\"Name\":\"Rotate\",\"type\":2,\"Enabled\":false,\"radius\":0.0,\"color\":4278190335,\"thicc\":6.0,\"LineEndB\":1}");
    }

    public override void OnStartingCast(uint source, uint castId)
    {
        if(castId != CastExaflare)
            return;
        var obj = source.GetObject();
        if(obj == null)
            return;

        var now = DateTime.Now;
        if((now - _lastExaTime).TotalSeconds > SequenceGapSeconds)
        {
            _exaDirections.Clear();
            _firstExaTime = now;
            _sequence++;
        }
        _lastExaTime = now;

        var dir = SnapDirection(new Vector2(obj.Position.X, obj.Position.Z));
        if(!_exaDirections.Contains(dir))
            _exaDirections.Add(dir);
    }

    public override void OnUpdate()
    {
        Controller.GetRegisteredElements().Each(x => x.Value.Enabled = false);
        if(_exaDirections.Count < 2 || (DateTime.Now - _firstExaTime).TotalSeconds > C.ShowSeconds)
            return;

        var first = _exaDirections[0];
        var step = ((_exaDirections[1] - first) % 8 + 8) % 8; // 1 = second exa is one step clockwise of the first
        int away;
        if(step == 1) away = -1;
        else if(step == 7) away = 1;
        else return; // unexpected spawn order; don't guess

        var target = ((first + away) % 8 + 8) % 8;
        var clockwise = away == -1; // rotate back towards the first exa
        var spot = MarkerSpots[target];

        if(Controller.TryGetElementByName("Target", out var t))
        {
            t.refX = spot.X;
            t.refY = spot.Y;
            t.overlayText = $"Go {MarkerLabels[target]}, then rotate {(clockwise ? "CW" : "CCW")}";
            t.Enabled = true;
        }

        if(C.ShowRotationArrow && Controller.TryGetElementByName("Rotate", out var r))
        {
            // Short arrow along the wall from the target marker towards the first exaflare.
            var from = WallPoint(target * 45f, C.ArrowRadius);
            var to = WallPoint(target * 45f + (clockwise ? 25f : -25f), C.ArrowRadius);
            r.refX = from.X;
            r.refY = from.Y;
            r.offX = to.X;
            r.offY = to.Y;
            r.Enabled = true;
        }
    }

    public override void OnReset()
    {
        _exaDirections.Clear();
        _sequence = 0;
        _firstExaTime = DateTime.MinValue;
        _lastExaTime = DateTime.MinValue;
    }

    // Compass direction from arena center, snapped to 0-7 (N, NE, E, SE, S, SW, W, NW).
    private static int SnapDirection(Vector2 pos)
    {
        var d = pos - Center;
        var compass = MathF.Atan2(d.X, -d.Y) * 180f / MathF.PI;
        compass = (compass % 360f + 360f) % 360f;
        return (int)MathF.Round(compass / 45f) % 8;
    }

    private static Vector2 WallPoint(float compass, float radius)
    {
        var rad = compass * MathF.PI / 180f;
        return new Vector2(Center.X + MathF.Sin(rad) * radius, Center.Y - MathF.Cos(rad) * radius);
    }

    public override void OnSettingsDraw()
    {
        ImGuiEx.TextWrapped("NAUR P6 Unlimited Wave Cannon (1 and 2): red line to the marker next to the first exaflare (away from the second), plus an arrow for the rotation direction. Display only.");
        ImGui.Checkbox("Show rotation arrow at the wall", ref C.ShowRotationArrow);
        ImGui.SetNextItemWidth(150f);
        ImGui.SliderFloat("Show for (seconds after first exaflare)", ref C.ShowSeconds, 5f, 30f);
        ImGui.SetNextItemWidth(150f);
        ImGui.SliderFloat("Rotation arrow distance from center", ref C.ArrowRadius, 10f, 19f);
        if(ImGui.CollapsingHeader("Debug"))
        {
            ImGuiEx.Text($"Unlimited Wave Cannon #{_sequence}");
            ImGuiEx.Text($"Exaflares seen: {string.Join(" -> ", _exaDirections.ConvertAll(x => MarkerLabels[x]))}");
        }
    }

    public class Config : IEzConfig
    {
        public bool ShowRotationArrow = true;
        public float ShowSeconds = 18f;
        public float ArrowRadius = 17f;
    }
}
