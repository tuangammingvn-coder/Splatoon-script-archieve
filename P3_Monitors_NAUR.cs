using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.Types;
using ECommons;
using ECommons.Configuration;
using ECommons.DalamudServices;
using ECommons.ImGuiMethods;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Splatoon;
using Splatoon.Serializables;
using Splatoon.SplatoonScripting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace SplatoonScriptsOfficial.Duties.Endwalker.The_Omega_Protocol;

/// <summary>
/// TOP P3 end: Monitors (Omega casts "Oversampled Wave Cannon"), NAUR strat, resolved from auto markers.
/// Monitors get Bind 1-3, everyone else Attack 1-5 (Allagan Melon / PF standard).
///   Omega hits Bind 1 + Bind 2 (its cleaved side)
///   Bind 1 cleaves North -> Attack 1 + Attack 2
///   Bind 2 cleaves South -> Attack 5 + Bind 3
///   Bind 3 cleaves the side Omega is NOT cleaving -> Attack 3 + Attack 4
/// Display only: reads casts, statuses and head markers; it never sends commands, markers, or moves/turns you.
/// </summary>
public unsafe class P3_Monitors_NAUR : SplatoonScript
{
    public override HashSet<uint>? ValidTerritories { get; } = [1122];
    public override Metadata? Metadata => new(1, "NAUR monitors (marker based)");

    private const uint CastCleaveEast = 31595; // Omega (facing North) cleaves its right side = East
    private const uint CastCleaveWest = 31596; // Omega cleaves its left side = West
    private const uint StatusMonitorRight = 3452;
    private const uint StatusMonitorLeft = 3453;

    // Marker array index in MarkingController.Markers: 0-4 = Attack1-5, 5-7 = Bind1-3.
    private static readonly string[] MarkerNames = ["Attack 1", "Attack 2", "Attack 3", "Attack 4", "Attack 5", "Bind 1", "Bind 2", "Bind 3"];

    // NAUR spots for the WEST cleave (Omega cleaves West, monitors 1/2 on the west side).
    // Measured from NAUR's "Monitor Positioning Diagram" against the 3rdRing waymarks (cardinals at 13.63y).
    // EAST cleave is the mirror (x -> 200 - x). Index matches MarkerNames.
    private static readonly Vector2[] WestSpots =
    [
        new(101.5f, 82.1f),  // Attack 1 - north, just outside Omega's cleave
        new(109.7f, 88.3f),  // Attack 2 - by marker 1
        new(117.9f, 95.3f),  // Attack 3 - east wall, north of center
        new(117.8f, 105.4f), // Attack 4 - east wall, south of center
        new(102.6f, 115.4f), // Attack 5 - south
        new(90.6f, 92.1f),   // Bind 1 - inner edge of marker 4 (slide left/right along this line)
        new(90.6f, 107.9f),  // Bind 2 - inner edge of marker 3 (slide left/right along this line)
        new(111.8f, 111.1f), // Bind 3 - bottom outer corner of marker 2 (can go further south)
    ];

    private Config C => Controller.GetConfig<Config>();

    public override void OnSetup()
    {
        Controller.RegisterElementFromCode("Spot", "{\"Name\":\"Spot\",\"Enabled\":false,\"radius\":0.8,\"thicc\":5.0,\"tether\":true,\"overlayVOffset\":2.0,\"overlayFScale\":1.4,\"overlayBGColor\":4278190080,\"overlayTextColor\":4294967295}");
        Controller.RegisterElementFromCode("Face", "{\"Name\":\"Face\",\"type\":2,\"Enabled\":false,\"radius\":0.0,\"thicc\":6.0,\"color\":4278255360,\"LineEndB\":1}");
        Controller.RegisterElementFromCode("Cleave", "{\"Name\":\"Cleave\",\"type\":2,\"Enabled\":false,\"radius\":0.0,\"thicc\":4.0,\"color\":4278222079,\"LineEndB\":1,\"overlayText\":\"monitor hits\",\"overlayVOffset\":0.5}");
        for(var i = 0; i < MarkerNames.Length; i++)
            Controller.RegisterElementFromCode($"All{i}", $"{{\"Name\":\"All{i}\",\"Enabled\":false,\"radius\":0.5,\"thicc\":2.0,\"color\":3372220415,\"overlayText\":\"{MarkerNames[i]}\",\"overlayVOffset\":1.0}}");
    }

    public override void OnUpdate()
    {
        Controller.GetRegisteredElements().Each(x => x.Value.Enabled = false);
        if(!TryGetCleave(out var cleaveEast))
            return;

        if(C.ShowAllSpots)
        {
            for(var i = 0; i < MarkerNames.Length; i++)
            {
                if(Controller.TryGetElementByName($"All{i}", out var all))
                {
                    var p = Spot(i, cleaveEast);
                    all.refX = p.X;
                    all.refY = p.Y;
                    all.Enabled = true;
                }
            }
        }

        var me = BasePlayer;
        if(me == null || !Controller.TryGetElementByName("Spot", out var spot))
            return;

        var marker = GetMarkerIndex(me.EntityId);
        if(marker < 0)
        {
            spot.Enabled = true;
            spot.radius = 0f;
            spot.tether = false;
            spot.refX = me.Position.X;
            spot.refY = me.Position.Z;
            spot.overlayText = "No Attack/Bind marker - check positions manually";
            return;
        }

        var pos = Spot(marker, cleaveEast);
        spot.radius = 0.8f;
        spot.tether = true;
        spot.refX = pos.X;
        spot.refY = pos.Y;
        spot.color = Controller.AttentionColor;
        spot.Enabled = true;

        if(marker < 5)
        {
            spot.overlayText = $"{MarkerNames[marker]}";
            return;
        }

        // Monitor player: work out which way to face so your monitor hits the right side.
        var cleaveDir = MonitorCleaveCompass(marker, cleaveEast);
        var side = GetMonitorSide(me);
        if(side == 0)
        {
            spot.overlayText = $"{MarkerNames[marker]} - your monitor hits {CompassName(cleaveDir)}";
        }
        else
        {
            // Facing compass f: right side = f + 90, left side = f - 90.
            var face = side > 0 ? cleaveDir - 90f : cleaveDir + 90f;
            face = (face % 360f + 360f) % 360f;
            spot.overlayText = $"{MarkerNames[marker]}: FACE {CompassName(face)} (monitor on your {(side > 0 ? "right" : "left")} hits {CompassName(cleaveDir)})";
            if(C.ShowFacingArrow && Controller.TryGetElementByName("Face", out var faceEl))
                SetLine(faceEl, pos, face, 3f);
        }

        if(C.ShowCleaveArrow && Controller.TryGetElementByName("Cleave", out var cleaveEl))
            SetLine(cleaveEl, pos, cleaveDir, 6f);
    }

    // Monitor cleave direction in compass degrees (0 = North, 90 = East).
    private static float MonitorCleaveCompass(int marker, bool cleaveEast) => marker switch
    {
        5 => 0f,                          // Bind 1 -> North
        6 => 180f,                        // Bind 2 -> South
        _ => cleaveEast ? 270f : 90f,     // Bind 3 -> side Omega is not cleaving
    };

    private static Vector2 Spot(int index, bool cleaveEast)
    {
        var p = WestSpots[index];
        return cleaveEast ? new Vector2(200f - p.X, p.Y) : p;
    }

    private static void SetLine(Element e, Vector2 from, float compass, float length)
    {
        var rad = compass * MathF.PI / 180f;
        e.refX = from.X;
        e.refY = from.Y;
        e.offX = from.X + MathF.Sin(rad) * length;
        e.offY = from.Y - MathF.Cos(rad) * length;
        e.Enabled = true;
    }

    private static string CompassName(float compass) => ((int)MathF.Round(compass / 90f) % 4) switch
    {
        0 => "NORTH",
        1 => "EAST",
        2 => "SOUTH",
        _ => "WEST",
    };

    private bool TryGetCleave(out bool cleaveEast)
    {
        var caster = Svc.Objects.OfType<IBattleChara>().FirstOrDefault(x => x.IsCasting && (x.CastActionId == CastCleaveEast || x.CastActionId == CastCleaveWest));
        cleaveEast = caster?.CastActionId == CastCleaveEast;
        return caster != null;
    }

    // 1 = monitor on your right, -1 = on your left, 0 = no monitor.
    private static int GetMonitorSide(IBattleChara c)
    {
        if(c.StatusList.Any(x => x != null && x.StatusId == StatusMonitorRight))
            return 1;
        if(c.StatusList.Any(x => x != null && x.StatusId == StatusMonitorLeft))
            return -1;
        return 0;
    }

    // Reads the head marker on this player from the game's local marker list (read only).
    private static int GetMarkerIndex(uint entityId)
    {
        var markers = MarkingController.Instance()->Markers;
        for(var i = 0; i < MarkerNames.Length && i < markers.Length; i++)
        {
            if(markers[i].ObjectId == entityId)
                return i;
        }
        return -1;
    }

    public override void OnSettingsDraw()
    {
        ImGuiEx.TextWrapped("NAUR Monitors (end of P3). Uses auto markers: monitors = Bind 1-3, everyone else = Attack 1-5. Shows your spot during Omega's Oversampled Wave Cannon cast, and for monitors which way to face. Display only - nothing is sent to the game.");
        ImGui.Checkbox("Show which way to face (monitors)", ref C.ShowFacingArrow);
        ImGui.Checkbox("Show where your monitor will hit", ref C.ShowCleaveArrow);
        ImGui.Checkbox("Show everyone's spots (small, labeled)", ref C.ShowAllSpots);

        if(ImGui.CollapsingHeader("Debug"))
        {
            var cast = TryGetCleave(out var east);
            ImGuiEx.Text($"Omega cast: {(cast ? (east ? "cleaves EAST" : "cleaves WEST") : "none")}");
            var me = BasePlayer;
            if(me != null)
            {
                var m = GetMarkerIndex(me.EntityId);
                ImGuiEx.Text($"My marker: {(m >= 0 ? MarkerNames[m] : "none")}");
                ImGuiEx.Text($"My monitor: {GetMonitorSide(me) switch { 1 => "right", -1 => "left", _ => "none" }}");
            }
        }
    }

    public class Config : IEzConfig
    {
        public bool ShowFacingArrow = true;
        public bool ShowCleaveArrow = true;
        public bool ShowAllSpots = false;
    }
}
