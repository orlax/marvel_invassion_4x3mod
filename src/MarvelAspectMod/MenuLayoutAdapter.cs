using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using NLog;
using Paris.Engine;
using Paris.Engine.Data;
using Paris.Engine.Menu;
using Paris.Engine.Menu.Control;

namespace MarvelAspectMod;

public static class MenuLayoutAdapter
{
    private static readonly Logger _log = LogManager.GetCurrentClassLogger();

    private sealed class OriginalState
    {
        public Vector3 InitialPosition;
        public Vector2? DialogBoxSize;
        public Rectangle? NinePatchSize;
        public Rectangle? AnimNinePatchSize;
        public Rectangle? ColoredBoxDimensions;
    }

    private static readonly ConditionalWeakTable<MenuObject, OriginalState> _originals =
        new ConditionalWeakTable<MenuObject, OriginalState>();

    private static OriginalState CaptureOrGetOriginal(MenuObject obj)
    {
        if (_originals.TryGetValue(obj, out OriginalState existing))
            return existing;

        var state = new OriginalState
        {
            InitialPosition = obj.InitialPosition
        };

        if (obj is DialogControl dc)
            state.DialogBoxSize = dc.BoxSize;
        if (obj is NinePatchControl np)
            state.NinePatchSize = np.Size;
        if (obj is AnimatedNinePatchControl anp)
            state.AnimNinePatchSize = anp.Size;
        if (obj is ColoredBoxControl cb)
            state.ColoredBoxDimensions = cb.Dimensions;

        _originals.Add(obj, state);
        return state;
    }

    private static void CaptureTree(MenuObject obj)
    {
        if (obj == null) return;
        CaptureOrGetOriginal(obj);
        if (obj.Children != null)
        {
            foreach (GameObject2d child in obj.Children)
            {
                if (child is MenuObject mo)
                    CaptureTree(mo);
            }
        }
    }

    private static void RestoreTree(MenuObject obj)
    {
        if (obj == null) return;
        if (string.Equals(obj.Name, "CharacterSelectionZone", StringComparison.OrdinalIgnoreCase) &&
            obj.Children != null && obj.Children.Count > 0)
        {
            return;
        }
        OriginalState orig = CaptureOrGetOriginal(obj);

        // Restore sizing first
        if (orig.DialogBoxSize.HasValue && obj is DialogControl dc)
            dc.BoxSize = orig.DialogBoxSize.Value;
        if (orig.NinePatchSize.HasValue && obj is NinePatchControl np)
            np.Size = orig.NinePatchSize.Value;
        if (orig.AnimNinePatchSize.HasValue && obj is AnimatedNinePatchControl anp)
            anp.Size = orig.AnimNinePatchSize.Value;
        if (orig.ColoredBoxDimensions.HasValue && obj is ColoredBoxControl cb)
            cb.Dimensions = orig.ColoredBoxDimensions.Value;

        // Restore non-recursive local position/initial position carefully:
        // Set InitialPosition & Position relative to what was saved
        SetObjPos(obj, orig.InitialPosition);

        if (obj.Children != null)
        {
            foreach (GameObject2d child in obj.Children)
            {
                if (child is MenuObject mo)
                    RestoreTree(mo);
            }
        }
    }

    /// <summary>
    /// Applies layout adaptation for the current EngineSettings.Singleton.GameResolution.
    /// Safe to call repeatedly (always computes from original 16:9 baseline).
    /// </summary>
    public static void Apply(GameMenu menu)
    {
        if (menu == null || menu.ObjectList == null) return;

        try
        {
            // First ensure all original 16:9 positions/sizes are captured before any modification
            foreach (MenuObject root in menu.ObjectList)
            {
                CaptureTree(root);
            }

            // Always restore to 16:9 baseline first so live switching never accumulates drift
            foreach (MenuObject root in menu.ObjectList)
            {
                RestoreTree(root);
            }

            float targetWidth = EngineSettings.Singleton.GameResolution.X;
            if (targetWidth >= AspectConfig.BaseWidth - 0.5f)
            {
                // Native 16:9 — restored to exact original baseline!
                return;
            }

            float delta = AspectConfig.BaseWidth - targetWidth;       // 120 for 4:3, 170 for Pocket DMG
            float halfDelta = (float)Math.Round(delta * 0.5f);        // 60 for 4:3, 85 for Pocket DMG

            bool isMainHud = menu.GetMenuObjectByName("PlayerPanels") != null &&
                             menu.GetMenuObjectByName("GoArrow") != null;
            bool isCharSelect = menu.GetMenuObjectByName("CharacterSelectionZone") != null;

            if (isMainHud)
            {
                AdaptMainHud(menu, targetWidth, delta, halfDelta);
            }
            else if (isCharSelect)
            {
                AdaptCharacterSelect(menu, targetWidth, delta, halfDelta);
            }
            else
            {
                AdaptGeneralMenu(menu, targetWidth, delta, halfDelta);
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[MarvelAspectMod] MenuLayoutAdapter.Apply error: {ex.Message}");
        }
    }

    private static void AdaptMainHud(GameMenu menu, float targetWidth, float delta, float halfDelta)
    {
        // 1. PlayerPanels: pack the 4 player panels cleanly into targetWidth
        MenuObject playerPanels = menu.GetMenuObjectByName("PlayerPanels");
        if (playerPanels != null && playerPanels.Children != null && playerPanels.Children.Count > 0)
        {
            var panels = new List<MenuObject>();
            foreach (GameObject2d c in playerPanels.Children)
            {
                if (c is MenuObject mo) panels.Add(mo);
            }

            if (panels.Count >= 2)
            {
                // Keep P1/P2 on top row, P3/P4 cleanly on second row (below P1/P2) on narrow screens
                // Each player panel is ~112px wide; 2 fit side-by-side effortlessly in both 360px and 310px!
                OriginalState orig0 = CaptureOrGetOriginal(panels[0]);
                OriginalState orig1 = CaptureOrGetOriginal(panels[1]);
                float origY = orig0.InitialPosition.Y;

                float col0X = Math.Min(orig0.InitialPosition.X, 4f);
                float col1X = (float)Math.Round(targetWidth * 0.5f) + 2f;

                if (targetWidth >= 355f && panels.Count == 2)
                {
                    col1X = Math.Max(col1X, targetWidth - 122f);
                }

                for (int i = 0; i < panels.Count; i++)
                {
                    OriginalState origP = CaptureOrGetOriginal(panels[i]);
                    float newX;
                    float newY = origP.InitialPosition.Y;

                    if (i == 0)
                    {
                        newX = col0X;
                    }
                    else if (i == 1)
                    {
                        newX = col1X;
                    }
                    else if (i == 2)
                    {
                        newX = col0X;
                        newY = origY + 34f;
                    }
                    else
                    {
                        newX = col1X;
                        newY = origY + 34f;
                    }

                    ShiftSubtreeByDelta(panels[i], newX - origP.InitialPosition.X, newY - origP.InitialPosition.Y);
                }
            }
        }

        // 2. GoArrow: right-anchored
        MenuObject goArrow = menu.GetMenuObjectByName("GoArrow");
        if (goArrow != null)
        {
            OriginalState orig = CaptureOrGetOriginal(goArrow);
            float targetX = Math.Max(targetWidth - 40f, orig.InitialPosition.X - delta);
            ShiftSubtreeByDelta(goArrow, targetX - orig.InitialPosition.X, 0f);
        }

        // 3. Center-anchored HUD groups (Boss, Pause, Options, Siege, Battery, Event, Perk, EndResult, Dialog)
        string[] centeredNames =
        {
            "BossHUD1", "BossHUD2", "BossIntro",
            "PauseMenu", "PauseTitle", "PauseSelection",
            "OptionsTitle",
            "SiegeGageGroup", "BatteryGroup",
            "EventHUD", "EventBuffHUD",
            "EquipmentDescriptionHUD",
            "PerkSelectHUD", "EndResultPanel",
            "CastleDoomEndFailure", "DialogBubble"
        };

        var handled = new HashSet<MenuObject>();
        if (playerPanels != null) handled.Add(playerPanels);
        if (goArrow != null) handled.Add(goArrow);

        foreach (string name in centeredNames)
        {
            MenuObject mo = menu.GetMenuObjectByName(name);
            if (mo != null && !IsAlreadyUnderHandled(mo, handled))
            {
                // Adapt children/widths inside PauseMenu / Options / Dialogs
                ClampWideControlsInSubtree(mo, targetWidth);
                ShiftSubtreeByDelta(mo, -halfDelta, 0f);
                handled.Add(mo);
            }
        }

        // 3b. OptionsSelection in Pause Menu: always place cleanly at left margin (even if parent PauseMenu shifted)
        MenuObject optSel = menu.GetMenuObjectByName("OptionsSelection");
        if (optSel != null)
        {
            float targetX = (targetWidth <= 320f) ? 14f : 20f;
            ShiftSubtreeByDelta(optSel, targetX - optSel.Position.X, 0f);
        }

        // 4. Resize any full-screen dimmers/fades in MainHUD
        foreach (MenuObject root in menu.ObjectList)
        {
            ResizeFullScreenBoxesInSubtree(root, targetWidth);
        }
    }

    private static void AdaptCharacterSelect(GameMenu menu, float targetWidth, float delta, float halfDelta)
    {
        // 1. Center MainBG
        MenuObject mainBg = menu.GetMenuObjectByName("MainBG");
        if (mainBg != null)
        {
            ShiftSubtreeByDelta(mainBg, -halfDelta, 0f);
        }

        // 2. Directly size & center CharacterSelectionZone BEFORE CharacterSelectionContainer builds the roster!
        //    CharacterSelectionContainer computes: maxCols = Width / 28, each column takes 32px (28 + 4 gap).
        //    For 310px: maxCols = 9 -> 9*32-4 = 284px (centered at X=13..297, 13px margins on both sides!)
        //    For 360px: maxCols = 10 -> 10*32-4 = 316px (centered at X=22..338, 22px margins on both sides!)
        if (menu.GetMenuObjectByName("CharacterSelectionZone") is ColoredBoxControl csz)
        {
            OriginalState orig = CaptureOrGetOriginal(csz);
            if ((csz.Children == null || csz.Children.Count == 0) && orig.ColoredBoxDimensions.HasValue)
            {
                Rectangle dim = orig.ColoredBoxDimensions.Value;
                int maxCols = Math.Max(4, ((int)targetWidth - 12) / 32);
                int zoneW = maxCols * 28;
                int zoneX = (int)Math.Round((targetWidth - zoneW) * 0.5f);
                csz.Dimensions = new Rectangle(0, dim.Y, zoneW, dim.Height);
                SetObjPos(csz, new Vector3(zoneX, orig.InitialPosition.Y, orig.InitialPosition.Z));
            }
        }

        // 3. Evenly distribute Panel0..Panel3 across targetWidth (originally at 0, 120, 240, 360)
        float panelSpan = Math.Max(120f, targetWidth - 110f);
        for (int i = 0; i < 4; i++)
        {
            MenuObject panel = menu.GetMenuObjectByName("Panel" + i);
            if (panel != null)
            {
                OriginalState orig = CaptureOrGetOriginal(panel);
                float newX = (float)Math.Round(panelSpan * i / 3f);
                ShiftSubtreeByDelta(panel, newX - orig.InitialPosition.X, 0f);
            }
        }

        // 4. Center overlays / popups (EveryoneReady, UnlockPopup, CustomArcadeSettings)
        string[] centered = { "EveryoneReady", "UnlockPopup", "CustomArcadeSettings" };
        foreach (string name in centered)
        {
            MenuObject mo = menu.GetMenuObjectByName(name);
            if (mo != null)
            {
                ClampWideControlsInSubtree(mo, targetWidth);
                ShiftSubtreeByDelta(mo, -halfDelta, 0f);
            }
        }

        // 5. Resize any full-screen fades/boxes
        foreach (MenuObject root in menu.ObjectList)
        {
            ResizeFullScreenBoxesInSubtree(root, targetWidth);
        }
    }

    private static void AdaptGeneralMenu(GameMenu menu, float targetWidth, float delta, float halfDelta)
    {
        foreach (MenuObject root in menu.ObjectList)
        {
            AdaptNode(root, targetWidth, delta, halfDelta, depth: 0);
        }
    }

    private static void AdaptNode(MenuObject obj, float targetWidth, float delta, float halfDelta, int depth)
    {
        if (obj == null) return;

        OriginalState orig = CaptureOrGetOriginal(obj);
        string name = obj.Name ?? string.Empty;

        // 0. Special handling for CharacterSelectionZone:
        //    CharacterSelectionContainer computes columns = Width / 28, and each column takes 32px (28 + 4 gap).
        //    Size & center this box so the entire hero roster wraps cleanly inside targetWidth!
        if (name.Equals("CharacterSelectionZone", StringComparison.OrdinalIgnoreCase) && obj is ColoredBoxControl csz && orig.ColoredBoxDimensions.HasValue)
        {
            if (obj.Children == null || obj.Children.Count == 0)
            {
                Rectangle dim = orig.ColoredBoxDimensions.Value;
                int maxCols = Math.Max(4, ((int)targetWidth - 12) / 32);
                int zoneW = maxCols * 28; // so (zoneW / 28) == maxCols!
                int zoneX = (int)Math.Round((targetWidth - zoneW) * 0.5f);
                csz.Dimensions = new Rectangle(0, dim.Y, zoneW, dim.Height);
                SetObjPos(obj, new Vector3(zoneX, orig.InitialPosition.Y, orig.InitialPosition.Z));
            }
            return;
        }

        // 1. Full-screen ColoredBoxControl (fades, dimmers, solid backdrops)
        if (obj is ColoredBoxControl cb && orig.ColoredBoxDimensions.HasValue)
        {
            Rectangle dim = orig.ColoredBoxDimensions.Value;
            if (dim.Width >= 400)
            {
                cb.Dimensions = new Rectangle(dim.X, dim.Y, (int)targetWidth, dim.Height);
                if (orig.InitialPosition.X <= 8f)
                {
                    SetObjPos(obj, new Vector3(0f, orig.InitialPosition.Y, orig.InitialPosition.Z));
                }
                else
                {
                    ShiftSubtreeByDelta(obj, -halfDelta, 0f);
                }
                return;
            }
        }

        // 2. Container GroupControl (at ANY position — in ParisEngine, children store absolute screen coords!)
        //    OR sliding full-screen panels like RightPanel that hold child groups.
        bool isContainer =
            (obj is GroupControl && obj.Children != null && obj.Children.Count > 0 && depth < 5) ||
            (name.Equals("RightPanel", StringComparison.OrdinalIgnoreCase) && obj.Children != null && obj.Children.Count > 0);

        if (isContainer)
        {
            // Check if children form a wide horizontal row (e.g. 4 panels spread across 480px)
            if (TryAdaptHorizontalPanelRow(obj, targetWidth))
            {
                return;
            }

            foreach (GameObject2d child in obj.Children)
            {
                if (child is MenuObject mo)
                    AdaptNode(mo, targetWidth, delta, halfDelta, depth + 1);
            }
            return;
        }

        // 3. Full-screen background art (center-crop horizontally so art fills edge-to-edge)
        bool looksLikeBg = IsBackgroundName(name);
        if (looksLikeBg && (obj is AnimatedObjectControl || obj is MenuTextureControl || obj is TiledAnimatedObjectControl))
        {
            ShiftSubtreeByDelta(obj, -halfDelta, 0f);
            return;
        }

        // 4. Wide left-anchored description/banner boxes (e.g., MainSectionDescriptionBG at X=10, DialogControl at X=23)
        float origX = orig.InitialPosition.X;
        if (obj is DialogControl dc && orig.DialogBoxSize.HasValue && origX <= 60f && orig.DialogBoxSize.Value.X >= 300f)
        {
            float marginX = Math.Min(origX, 12f);
            dc.BoxSize = new Vector2(targetWidth - marginX * 2f, orig.DialogBoxSize.Value.Y);
            ShiftSubtreeByDelta(obj, marginX - origX, 0f);
            return;
        }
        if (obj is NinePatchControl np && orig.NinePatchSize.HasValue && origX <= 40f && orig.NinePatchSize.Value.Width >= 300)
        {
            float marginX = Math.Min(origX, 8f);
            Rectangle sz = orig.NinePatchSize.Value;
            np.Size = new Rectangle(sz.X, sz.Y, (int)(targetWidth - marginX * 2f), sz.Height);
            ShiftSubtreeByDelta(obj, marginX - origX, 0f);
            return;
        }
        if (obj is AnimatedNinePatchControl anp && orig.AnimNinePatchSize.HasValue && origX <= 40f && orig.AnimNinePatchSize.Value.Width >= 300)
        {
            float marginX = Math.Min(origX, 8f);
            Rectangle sz = orig.AnimNinePatchSize.Value;
            anp.Size = new Rectangle(sz.X, sz.Y, (int)(targetWidth - marginX * 2f), sz.Height);
            ShiftSubtreeByDelta(obj, marginX - origX, 0f);
            return;
        }

        // 5. OptionsSelection: pull left cleanly to give maximum room for both labels and values
        if (name.Equals("OptionsSelection", StringComparison.OrdinalIgnoreCase))
        {
            float targetX = (targetWidth <= 320f) ? 14f : 20f;
            ShiftSubtreeByDelta(obj, targetX - origX, 0f);
            return;
        }

        // 6. Clamp wide controls inside this widget before positioning
        ClampWideControlsInSubtree(obj, targetWidth);

        // 7. Anchor-aware horizontal shift based on original absolute X and selection bounds
        Rectangle zone = SafeGetSelectionZone(obj);
        float ratio = targetWidth / AspectConfig.BaseWidth;

        float dx;
        if (origX >= 330f)
        {
            // Right-anchored element (e.g., MainMenuSelection at 448, VersionNumber at 478)
            dx = -delta;
        }
        else if (origX <= 115f && (zone.Width == 0 || zone.Right <= 280))
        {
            // Left-anchored element -> keep near left edge (scale margin softly)
            float newX = (origX <= 12f) ? origX : (float)Math.Round(origX * ratio);
            dx = newX - origX;
        }
        else if (zone.Width >= 340)
        {
            // Wide centered element spanning most of the screen
            dx = -halfDelta;
        }
        else
        {
            // Center-anchored element -> shift by -halfDelta so 240 maps to targetWidth/2
            dx = -halfDelta;
        }

        // Safety clamp: prevent left-side widgets from shifting off-screen left
        if (origX >= 0f && origX + dx < 4f && !looksLikeBg)
        {
            dx = 4f - origX;
        }

        ShiftSubtreeByDelta(obj, dx, 0f);
    }

    private static bool TryAdaptHorizontalPanelRow(MenuObject group, float targetWidth)
    {
        if (group.Children == null || group.Children.Count < 3 || group.Children.Count > 6)
            return false;

        // Check if children are all SubMenuControls or GroupControls at similar Y spread horizontally across > targetWidth
        var children = new List<MenuObject>();
        float minX = float.MaxValue, maxX = float.MinValue;
        float minY = float.MaxValue, maxY = float.MinValue;

        foreach (GameObject2d c in group.Children)
        {
            if (c is not MenuObject mo) continue;
            if (!(mo is SubMenuControl || mo is GroupControl)) return false;
            OriginalState st = CaptureOrGetOriginal(mo);
            children.Add(mo);
            minX = Math.Min(minX, st.InitialPosition.X);
            maxX = Math.Max(maxX, st.InitialPosition.X);
            minY = Math.Min(minY, st.InitialPosition.Y);
            maxY = Math.Max(maxY, st.InitialPosition.Y);
        }

        if (children.Count < 3) return false;
        if (maxY - minY > 24f) return false;           // not a single horizontal row
        if (maxX - minX < 220f) return false;          // not a wide row

        // Compress horizontal spacing proportionally to fit targetWidth
        float margin = 6f;
        float oldSpan = maxX - minX;
        float approxItemWidth = oldSpan / (children.Count - 1);
        float newSpan = Math.Max(60f, targetWidth - margin * 2f - Math.Min(approxItemWidth * 0.75f, 80f));

        foreach (MenuObject mo in children)
        {
            OriginalState st = CaptureOrGetOriginal(mo);
            float t = (st.InitialPosition.X - minX) / oldSpan;
            float newX = (float)Math.Round(margin + t * newSpan);
            ShiftSubtreeByDelta(mo, newX - st.InitialPosition.X, 0f);
        }

        return true;
    }

    private static void ClampWideControlsInSubtree(MenuObject obj, float targetWidth)
    {
        if (obj == null) return;
        OriginalState orig = CaptureOrGetOriginal(obj);
        float maxBoxW = targetWidth - 20f;
        float maxFrameW = targetWidth - 8f;

        if (obj is DialogControl dc && orig.DialogBoxSize.HasValue)
        {
            Vector2 bs = orig.DialogBoxSize.Value;
            if (bs.X > maxBoxW)
            {
                dc.BoxSize = new Vector2(maxBoxW, bs.Y);
            }
        }
        else if (obj is NinePatchControl np && orig.NinePatchSize.HasValue)
        {
            Rectangle sz = orig.NinePatchSize.Value;
            if (sz.Width > (int)maxFrameW)
            {
                int diff = sz.Width - (int)maxFrameW;
                np.Size = new Rectangle(sz.X + diff / 2, sz.Y, (int)maxFrameW, sz.Height);
            }
        }
        else if (obj is AnimatedNinePatchControl anp && orig.AnimNinePatchSize.HasValue)
        {
            Rectangle sz = orig.AnimNinePatchSize.Value;
            if (sz.Width > (int)maxFrameW)
            {
                int diff = sz.Width - (int)maxFrameW;
                anp.Size = new Rectangle(sz.X + diff / 2, sz.Y, (int)maxFrameW, sz.Height);
            }
        }
        else if (obj is ColoredBoxControl cb && orig.ColoredBoxDimensions.HasValue)
        {
            Rectangle dim = orig.ColoredBoxDimensions.Value;
            if (dim.Width >= 400)
            {
                cb.Dimensions = new Rectangle(dim.X, dim.Y, (int)targetWidth, dim.Height);
            }
            else if (dim.Width > (int)maxFrameW)
            {
                int diff = dim.Width - (int)maxFrameW;
                cb.Dimensions = new Rectangle(dim.X + diff / 2, dim.Y, (int)maxFrameW, dim.Height);
            }
        }

        if (obj.Children != null)
        {
            foreach (GameObject2d child in obj.Children)
            {
                if (child is MenuObject mo)
                    ClampWideControlsInSubtree(mo, targetWidth);
            }
        }
    }

    private static void ResizeFullScreenBoxesInSubtree(MenuObject obj, float targetWidth)
    {
        if (obj == null) return;
        OriginalState orig = CaptureOrGetOriginal(obj);
        if (obj is ColoredBoxControl cb && orig.ColoredBoxDimensions.HasValue && orig.ColoredBoxDimensions.Value.Width >= 400)
        {
            Rectangle dim = orig.ColoredBoxDimensions.Value;
            cb.Dimensions = new Rectangle(dim.X, dim.Y, (int)targetWidth, dim.Height);
        }
        if (obj.Children != null)
        {
            foreach (GameObject2d child in obj.Children)
            {
                if (child is MenuObject mo)
                    ResizeFullScreenBoxesInSubtree(mo, targetWidth);
            }
        }
    }

    private static bool IsBackgroundName(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        return name.Equals("BG", StringComparison.OrdinalIgnoreCase)
            || name.Equals("MainBG", StringComparison.OrdinalIgnoreCase)
            || name.Equals("BGFadeIn", StringComparison.OrdinalIgnoreCase)
            || name.Equals("TitleScreen", StringComparison.OrdinalIgnoreCase)
            || name.IndexOf("Background", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("Backdrop", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static bool IsAlreadyUnderHandled(MenuObject obj, HashSet<MenuObject> handled)
    {
        MenuObject cur = obj.Parent;
        while (cur != null)
        {
            if (handled.Contains(cur)) return true;
            cur = cur.Parent;
        }
        return false;
    }

    private static Rectangle SafeGetSelectionZone(MenuObject obj)
    {
        try
        {
            return obj.GetSelectionZone();
        }
        catch
        {
            return Rectangle.Empty;
        }
    }

    private static void ShiftSubtreeByDelta(MenuObject obj, float dx, float dy)
    {
        if (Math.Abs(dx) < 0.01f && Math.Abs(dy) < 0.01f) return;
        Vector3 delta = new Vector3(dx, dy, 0f);
        obj.InitialPosition = obj.InitialPosition + delta;
        obj.Position = obj.Position + delta;
    }

    private static readonly System.Reflection.FieldInfo _initialPositionField =
        typeof(GameObject2d).GetField("_initialPosition",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

    private static void SetObjPos(MenuObject obj, Vector3 pos)
    {
        obj.NonRecursivePosition = pos;
        // Keep InitialPosition in sync without double-shifting children during restore
        // (children restore themselves in RestoreTree)
        _initialPositionField?.SetValue(obj, pos);
    }
}
