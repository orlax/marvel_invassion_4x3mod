using System;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using NLog;
using Paris;
using Paris.Engine;
using Paris.Engine.Data;
using Paris.Engine.Graphics;
using Paris.Engine.Graphics.Animations;
using Paris.Engine.Helper;
using Paris.Engine.Localisation;
using Paris.Engine.Menu;
using Paris.Engine.Menu.Control;
using Paris.Engine.Scene;
using Paris.Game;
using Paris.Game.Camera;
using Paris.Game.HUD;
using Paris.Game.Menu;
using Paris.Game.Menu.Control;
using Paris.Game.Triggers;

namespace MarvelAspectMod;

/// <summary>
/// Hooks invoked by patched Game.exe.
/// Handles beat-'em-up camera panning in locked rooms, Options menu integration, and MainHUD sync.
/// </summary>
public static class GameAspectHooks
{
    private static readonly Logger _log = LogManager.GetCurrentClassLogger();

    private static bool _subscribed;

    private static readonly List<WeakReference<SelectionMenuControl>> _trackedOptionMenus =
        new List<WeakReference<SelectionMenuControl>>();
    private static readonly List<WeakReference<MainHUD>> _trackedMainHuds =
        new List<WeakReference<MainHUD>>();

    // Reflection caches
    private static readonly FieldInfo _camDestPos =
        typeof(GameCamera2d).GetField("_destPosition", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo _camGroupTargetPos =
        typeof(GameCamera2d).GetField("_groupTargetPosition", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly MethodInfo _camUpdateGroupTarget =
        typeof(GameCamera2d).GetMethod("UpdateGroupTargetPosition", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly MethodInfo _cbtFindLimits =
        typeof(CameraBlockTrigger).GetMethod("FindCamBlockZoneLimits", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo _optOffsetField =
        typeof(OptionSelectionItem).GetField("_optionOffset", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo _optArrowLeft =
        typeof(Options).GetField("_arrowLeftTexture", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo _optArrowRight =
        typeof(Options).GetField("_arrowRightTexture", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo _hudGoArrowDefaultX =
        typeof(MainHUD).GetField("_goArrowDefaultXPosition", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo _hudGoArrowAnim =
        typeof(MainHUD).GetField("_goArrowAnim", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo _cscCharactersGroup =
        typeof(CharacterSelectionContainer).GetField("_charactersGroup", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo _cscMode =
        typeof(CharacterSelectionContainer).GetField("_mode", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo _logoAnimatedLogo =
        typeof(LogoScreen).GetField("_animatedLogo", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo _logoPosField =
        typeof(LogoScreen).GetField("_logoPos", BindingFlags.Instance | BindingFlags.NonPublic);

    private static void EnsureSubscribed()
    {
        if (_subscribed) return;
        _subscribed = true;
        AspectModHooks.OnResolutionChanged += OnResolutionChanged;
    }

    private static void OnResolutionChanged()
    {
        try
        {
            // 1. Recompute CameraBlockTrigger path limits for all camera blocks in active scene
            if (Scene2d.Active != null && _cbtFindLimits != null)
            {
                var blocks = Scene2d.Active.GetGameObjectsOfType<CameraBlockTrigger>();
                if (blocks != null)
                {
                    foreach (GameObject2d go in blocks)
                    {
                        if (go is CameraBlockTrigger cbt)
                        {
                            try { _cbtFindLimits.Invoke(cbt, null); } catch { }
                        }
                    }
                }
            }

            // 2. Refresh option widths in any live Options menus
            RefreshAllOptionMenuWidths();

            // 3. Refresh MainHUD GoArrow default X
            for (int i = _trackedMainHuds.Count - 1; i >= 0; i--)
            {
                if (!_trackedMainHuds[i].TryGetTarget(out MainHUD hud))
                {
                    _trackedMainHuds.RemoveAt(i);
                }
                else
                {
                    SyncMainHudGoArrow(hud);
                }
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[MarvelAspectMod] GameAspectHooks.OnResolutionChanged error: {ex.Message}");
        }
    }

    /// <summary>
    /// Called at the end of BeatEmUpCamera.UpdateTargetPosition(float deltaTime, bool reset).
    /// Allows smooth horizontal panning inside locked rooms (CameraBlockTrigger) when the room is
    /// wider than the 4:3 (360px) or Pocket DMG (310px) viewport, while staying strictly inside room walls.
    /// </summary>
    public static void OnBeatEmUpCameraUpdateTarget(BeatEmUpCamera cam, float deltaTime, bool reset)
    {
        EnsureSubscribed();
        if (cam == null || !AspectConfig.IsNarrowMode) return;
        if (cam.InCutscene || cam.CameraBlock == null) return;
        if (cam.Targets == null || cam.Targets.Count == 0) return;

        try
        {
            Rectangle zone = cam.CameraBlock.ZoneAtWorldPos;
            Vector2 viewSize = cam.Size / cam.Zoom;

            // Only need extra panning if the room is wider than the current viewport
            if (zone.Width <= viewSize.X + 1f)
                return;

            // If there are no waypoints (static boss / Castle Doom arena), BeatEmUpCamera didn't update
            // _groupTargetPosition yet — update it now so we can track the players!
            if (cam.Waypoints == null && _camUpdateGroupTarget != null)
            {
                _camUpdateGroupTarget.Invoke(cam, new object[] { deltaTime, reset });
            }

            if (_camGroupTargetPos == null || _camDestPos == null)
                return;

            Vector2 groupTarget = (Vector2)_camGroupTargetPos.GetValue(cam);
            Vector3 destPos = (Vector3)_camDestPos.GetValue(cam);

            float minX = zone.Left;
            float maxX = zone.Right - viewSize.X;
            if (maxX < minX)
            {
                minX = maxX = zone.Center.X - viewSize.X * 0.5f;
            }

            float desiredX = (groupTarget.X - viewSize.X * 0.5f).Clamp(minX, maxX);

            if (reset || deltaTime <= 0f)
            {
                destPos.X = desiredX;
            }
            else
            {
                // Smoothly pan toward desiredX at camera follow speed (at least 180 px/s so it feels responsive)
                float maxStep = Math.Max(cam.MaxSpeed, 180f) * deltaTime;
                float diff = desiredX - destPos.X;
                destPos.X += diff.Clamp(-maxStep, maxStep);
            }

            // Also ensure Y stays inside zone bounds for static rooms
            if (cam.Waypoints == null)
            {
                float minY = zone.Top;
                float maxY = zone.Bottom - viewSize.Y;
                if (maxY >= minY)
                {
                    float desiredY = (groupTarget.Y - viewSize.Y * 0.5f).Clamp(minY, maxY);
                    destPos.Y = desiredY;
                }
                else
                {
                    destPos.Y = zone.Center.Y - viewSize.Y * 0.5f;
                }
            }

            _camDestPos.SetValue(cam, destPos);
        }
        catch (Exception ex)
        {
            _log.Warn($"[MarvelAspectMod] OnBeatEmUpCameraUpdateTarget error: {ex.Message}");
        }
    }

    /// <summary>
    /// Called at the end of Options.SetupOptions(MenuSchemes, SelectionMenuControl).
    /// Adds the "ASPECT RATIO" option and clamps all option widths to fit 360px / 310px screens.
    /// </summary>
    public static void OnOptionsSetup(Options options, Options.MenuSchemes scheme, SelectionMenuControl selectionControl)
    {
        EnsureSubscribed();
        if (options == null || selectionControl == null) return;

        try
        {
            TrackWeak(_trackedOptionMenus, selectionControl);

            int optionWidth = ComputeOptionItemWidth(selectionControl);
            var style = MenuHelper.GetDefaultTextSelectionStyle();

            var aspectItem = new OptionSelectionItem(new LocID(), optionWidth, style)
            {
                Text = "ASPECT RATIO",
                ArrowLeftTexture = _optArrowLeft?.GetValue(options) as Texture2D,
                ArrowRightTexture = _optArrowRight?.GetValue(options) as Texture2D,
                ArrowLeftColor = GameColors.ArrowLeftColor,
                ArrowRightColor = GameColors.ArrowRightColor
            };

            aspectItem.AddOption(AspectConfig.GetModeDisplayName(AspectMode.Auto));
            aspectItem.AddOption(AspectConfig.GetModeDisplayName(AspectMode.Widescreen16x9));
            aspectItem.AddOption(AspectConfig.GetModeDisplayName(AspectMode.Classic4x3));
            aspectItem.AddOption(AspectConfig.GetModeDisplayName(AspectMode.PocketDMG));
            aspectItem.Value = (int)AspectConfig.Mode;
            aspectItem.OptionChangedCallback = item =>
            {
                if (item is OptionSelectionItem opt)
                {
                    AspectModHooks.SetModeAndApplyLive((AspectMode)opt.Value);
                    options.HaveChanged = true;
                }
            };

            // Insert right after the display/resolution items if possible, otherwise append
            selectionControl.Add(aspectItem);

            // Clamp option widths for all OptionSelectionItems so they fit cleanly on 4:3 and Pocket DMG
            ApplyOptionWidths(selectionControl, optionWidth);
            selectionControl.RefreshPositioning();
        }
        catch (Exception ex)
        {
            _log.Warn($"[MarvelAspectMod] OnOptionsSetup error: {ex.Message}");
        }
    }

    /// <summary>
    /// Called at the end of MainHUD.Init() and MainHUD.Reset().
    /// Keeps GoArrow default X synced to the adapted HUD width.
    /// </summary>
    public static void OnMainHUDReady(MainHUD hud)
    {
        EnsureSubscribed();
        if (hud == null) return;
        TrackWeak(_trackedMainHuds, hud);
        SyncMainHudGoArrow(hud);
    }

    /// <summary>
    /// Called at the end of CharacterSelectionContainer..ctor(GameMenu, CharacterSelectMode).
    /// Re-lays out the hero portrait grid with tight 2px spacing on Pocket DMG (310px) and
    /// exact visual pixel centering so ALL 19+ heroes fit cleanly in 2 rows with zero cropping.
    /// </summary>
    public static void OnCharacterSelectionContainerReady(CharacterSelectionContainer container)
    {
        EnsureSubscribed();
        if (container == null || !AspectConfig.IsNarrowMode) return;

        try
        {
            if (_cscMode?.GetValue(container) is CharacterSelectMode mode && mode != CharacterSelectMode.CharacterSelectMenu)
                return;

            var group = _cscCharactersGroup?.GetValue(container) as ColoredBoxControl;
            var panels = container.Panels;
            if (group == null || panels == null || panels.Length == 0 || group.Children == null || group.Children.Count == 0)
                return;

            var items = panels[0]?.CharSelection?.Items;
            if (items == null || items.Count == 0)
                return;

            int count = items.Count;
            float targetWidth = EngineSettings.Singleton.GameResolution.X;

            const int iconW = 28;
            const int iconH = 28;
            const int rowGap = 4;
            int cols = (int)Math.Ceiling(count / 2f);
            // Pick horizontal gap so the widest row always fits cleanly inside targetWidth with margins
            int colGap = 4;
            while (colGap > 1 && (cols * iconW + (cols - 1) * colGap) > (int)targetWidth - 8)
            {
                colGap--;
            }

            // Detect actual visual horizontal offset of the first portrait relative to its Position2D.X
            // (HeroGrid sprites can have a non-zero pivot/origin offset!)
            float spriteOffsetX = 0f;
            if (group.Children[0] is AnimatedObjectControl firstBg)
            {
                Rectangle rect = firstBg.GetSelectionZone();
                if (rect.Width > 0)
                {
                    spriteOffsetX = rect.Left - firstBg.Position2D.X;
                }
            }

            // Keep the vertical center of the existing grid
            float origTopY = items[0].Position2D.Y;

            for (int i = 0; i < count && i < group.Children.Count; i++)
            {
                int row = i / cols;
                int col = i % cols;
                int itemsInThisRow = (row == 0) ? cols : (count - cols);
                float rowWidth = itemsInThisRow * iconW + (itemsInThisRow - 1) * colGap;

                // Visual left edge of this row should be (targetWidth - rowWidth) / 2
                float visualStartX = (float)Math.Floor((targetWidth - rowWidth) * 0.5f);
                float targetPosX = visualStartX - spriteOffsetX + col * (iconW + colGap);
                float targetPosY = origTopY + row * (iconH + rowGap);

                if (group.Children[i] is MenuObject bgObj)
                {
                    Vector3 delta = new Vector3(targetPosX - bgObj.Position2D.X, targetPosY - bgObj.Position2D.Y, 0f);
                    ShiftMenuObjectTreeExact(bgObj, delta);
                }

                // Update SelectionItem position (shared across all panels)
                items[i].Position2D = new Vector2(targetPosX, targetPosY);
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[MarvelAspectMod] OnCharacterSelectionContainerReady error: {ex.Message}");
        }
    }

    /// <summary>
    /// Called at the end of LogoScreen.LoadNextLogo().
    /// Horizontally centers the Tribute Games and DotEmu startup logos on 4:3 and Pocket DMG screens.
    /// </summary>
    public static void OnLogoScreenLoadNextLogo(LogoScreen logoScreen)
    {
        if (logoScreen == null || !AspectConfig.IsNarrowMode) return;
        try
        {
            float targetWidth = EngineSettings.Singleton.GameResolution.X;
            float halfDelta = (float)Math.Round((AspectConfig.BaseWidth - targetWidth) * 0.5f);

            if (_logoAnimatedLogo?.GetValue(logoScreen) is Animator2d anim && anim.Visible && _logoPosField != null)
            {
                Vector2 origPos = (Vector2)_logoPosField.GetValue(logoScreen);
                anim.SetPosition(new Vector2(origPos.X - halfDelta, origPos.Y));
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[MarvelAspectMod] OnLogoScreenLoadNextLogo error: {ex.Message}");
        }
    }

    private static readonly FieldInfo _goInitialPosField =
        typeof(GameObject2d).GetField("_initialPosition", BindingFlags.Instance | BindingFlags.NonPublic);

    private static void ShiftMenuObjectTreeExact(MenuObject obj, Vector3 delta)
    {
        if (obj == null) return;
        Vector3 newPos = obj.Position + delta;
        obj.NonRecursivePosition = newPos;
        _goInitialPosField?.SetValue(obj, newPos);

        if (obj.Children != null)
        {
            foreach (GameObject2d child in obj.Children)
            {
                if (child is MenuObject childMo)
                {
                    ShiftMenuObjectTreeExact(childMo, delta);
                }
            }
        }
    }

    private static void SyncMainHudGoArrow(MainHUD hud)
    {
        try
        {
            if (_hudGoArrowAnim?.GetValue(hud) is AnimatedObjectControl goArrow && _hudGoArrowDefaultX != null)
            {
                _hudGoArrowDefaultX.SetValue(hud, goArrow.Position2D.X);
            }
        }
        catch { }
    }

    private static int ComputeOptionItemWidth(SelectionMenuControl selectionControl)
    {
        float w = EngineSettings.Singleton != null ? EngineSettings.Singleton.GameResolution.X : AspectConfig.BaseWidth;
        if (w >= AspectConfig.BaseWidth - 0.5f)
            return 340;
        // Option value text is centered at (selectionControl.Position.X + _optionOffset).
        // Reserve rightPad from the right edge so centered values like "WINDOWED", "1440x1080", "POCKET DMG" never clip.
        float selX = (selectionControl != null && selectionControl.Position.X > 0f && selectionControl.Position.X < 100f)
            ? selectionControl.Position.X
            : ((w <= 320f) ? 14f : 20f);
        float rightPad = (w <= 320f) ? 56f : 64f;
        return Math.Max(160, Math.Min(340, (int)(w - selX - rightPad)));
    }

    private static void ApplyOptionWidths(SelectionMenuControl selectionControl, int width)
    {
        if (selectionControl?.Items == null || _optOffsetField == null) return;
        foreach (SelectionItem item in selectionControl.Items)
        {
            if (item is OptionSelectionItem opt)
            {
                _optOffsetField.SetValue(opt, width);
            }
        }
    }

    private static void RefreshAllOptionMenuWidths()
    {
        for (int i = _trackedOptionMenus.Count - 1; i >= 0; i--)
        {
            if (!_trackedOptionMenus[i].TryGetTarget(out SelectionMenuControl ctrl))
            {
                _trackedOptionMenus.RemoveAt(i);
            }
            else
            {
                ApplyOptionWidths(ctrl, ComputeOptionItemWidth(ctrl));
                try { ctrl.RefreshPositioning(); } catch { }
            }
        }
    }

    private static void TrackWeak<T>(List<WeakReference<T>> list, T item) where T : class
    {
        for (int i = list.Count - 1; i >= 0; i--)
        {
            if (!list[i].TryGetTarget(out T target))
            {
                list.RemoveAt(i);
            }
            else if (ReferenceEquals(target, item))
            {
                return;
            }
        }
        list.Add(new WeakReference<T>(item));
    }
}
