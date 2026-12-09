using System;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using NLog;
using Paris.Engine.Context;
using Paris.Engine.Cutscenes;
using Paris.Engine.Data;
using Paris.Engine.Graphics;
using Paris.Engine.Menu;
using Paris.Engine.Menu.Control;
using Paris.Engine.Scene;

namespace MarvelAspectMod;

/// <summary>
/// Hooks invoked by patched ParisEngine.dll.
/// Only references ParisEngine and FNA types so ParisEngine never triggers loading Game.exe types prematurely.
/// </summary>
public static class AspectModHooks
{
    private static readonly Logger _log = LogManager.GetCurrentClassLogger();

    private static readonly List<WeakReference<GameMenu>> _trackedMenus = new List<WeakReference<GameMenu>>();
    private static readonly List<WeakReference<MenuContext>> _trackedContexts = new List<WeakReference<MenuContext>>();

    public static event Action OnResolutionChanged;

    // Reflection caches for live render target recreation
    private static readonly FieldInfo _cmPostRT = typeof(ContextManager).GetField("_postRenderTarget", BindingFlags.Static | BindingFlags.NonPublic);
    private static readonly FieldInfo _cmDisplayRT = typeof(ContextManager).GetField("_displayRenderTarget", BindingFlags.Static | BindingFlags.NonPublic);
    private static readonly FieldInfo _cmViewport = typeof(ContextManager).GetField("_contextRenderViewport", BindingFlags.Static | BindingFlags.NonPublic);
    private static readonly FieldInfo _cmProjection = typeof(ContextManager).GetField("_contextRenderProjection", BindingFlags.Static | BindingFlags.NonPublic);
    private static readonly FieldInfo _s2dHudViews = typeof(Scene2d).GetField("_hudViews", BindingFlags.Static | BindingFlags.NonPublic);
    private static readonly FieldInfo _s2dWipeViews = typeof(Scene2d).GetField("_wipeTransitionViews", BindingFlags.Static | BindingFlags.NonPublic);
    private static readonly FieldInfo _mcButtonDisplay = typeof(MenuContext).GetField("_buttonDisplay", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly PropertyInfo _mcSecondaryTarget = typeof(MenuContext).GetProperty("SecondaryTarget", BindingFlags.Static | BindingFlags.Public);
    private static readonly PropertyInfo _bdOrigin = typeof(ButtonDisplay).GetProperty("Origin", BindingFlags.Instance | BindingFlags.Public);

    /// <summary>
    /// Called at the start of Renderer.Init() before SetBackBuffer() and SetViewport().
    /// </summary>
    public static void OnRendererInitBefore(Renderer renderer)
    {
        try
        {
            AspectConfig.EnsureLoaded(renderer?.GraphicsDevice);
            if (EngineSettings.Singleton != null)
            {
                EngineSettings.Singleton.GameResolution = AspectConfig.CurrentResolution;
                _log.Info($"[MarvelAspectMod] Set GameResolution in Renderer.Init -> {AspectConfig.CurrentResolution.X}x{AspectConfig.CurrentResolution.Y}");
            }
        }
        catch (Exception ex)
        {
            _log.Error($"[MarvelAspectMod] OnRendererInitBefore error: {ex}");
        }
    }

    /// <summary>
    /// Called at the start of ContextManager.Init() before render targets are created.
    /// </summary>
    public static void OnContextManagerInitBefore(ContextManager ctx)
    {
        try
        {
            AspectConfig.EnsureLoaded(Renderer.Singleton?.GraphicsDevice);
            if (EngineSettings.Singleton != null)
            {
                EngineSettings.Singleton.GameResolution = AspectConfig.CurrentResolution;
            }
        }
        catch (Exception ex)
        {
            _log.Error($"[MarvelAspectMod] OnContextManagerInitBefore error: {ex}");
        }
    }

    /// <summary>
    /// Called at the end of GameMenu.Init() and GameMenu.Reset().
    /// </summary>
    public static void OnGameMenuReady(GameMenu menu)
    {
        if (menu == null) return;
        TrackWeak(_trackedMenus, menu);
        MenuLayoutAdapter.Apply(menu);
    }

    /// <summary>
    /// Called at the end of MenuContext.Init() and MenuContext.Reset().
    /// </summary>
    public static void OnMenuContextReady(MenuContext ctx)
    {
        if (ctx == null) return;
        TrackWeak(_trackedContexts, ctx);
        UpdateMenuContextButtonDisplay(ctx);
    }

    /// <summary>
    /// Called at the end of CutscenePlayer.Init() and start of Cutscene.Render(Vector3, float).
    /// Centers standalone pre-level picture/illustration cinematics (CutsceneContext / Scene == null / RenderedAsOverlay) horizontally.
    /// </summary>
    public static void OnCutscenePlayerInit(CutscenePlayer player)
    {
        if (player?.Cutscene != null)
        {
            OnCutsceneRenderBefore(player.Cutscene);
        }
    }

    public static void OnCutsceneRenderBefore(Cutscene cutscene)
    {
        try
        {
            if (cutscene == null) return;

            bool isFullscreenCinematic =
                ContextManager.Singleton?.CurrentContext is CutsceneContext ||
                cutscene.CutscenePlayer == null ||
                cutscene.CutscenePlayer.Scene == null ||
                cutscene.CutscenePlayer.RenderedAsOverlay;

            if (!isFullscreenCinematic)
                return;

            float targetWidth = EngineSettings.Singleton != null
                ? EngineSettings.Singleton.GameResolution.X
                : AspectConfig.BaseWidth;

            if (targetWidth < AspectConfig.BaseWidth - 0.5f)
            {
                float offsetX = -(float)Math.Round((AspectConfig.BaseWidth - targetWidth) * 0.5f);
                cutscene.RenderOffset = new Vector2(offsetX, 0f);
            }
            else
            {
                cutscene.RenderOffset = Vector2.Zero;
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[MarvelAspectMod] OnCutsceneRenderBefore error: {ex.Message}");
        }
    }

    /// <summary>
    /// Switches aspect mode and applies the new resolution live across Renderer, ContextManager, Scene2d, Cameras, and all active Menus.
    /// </summary>
    public static void SetModeAndApplyLive(AspectMode mode)
    {
        try
        {
            GraphicsDevice gd = Renderer.Singleton?.GraphicsDevice;
            AspectConfig.SetMode(mode, gd);
            ApplyResolutionLive();
        }
        catch (Exception ex)
        {
            _log.Error($"[MarvelAspectMod] SetModeAndApplyLive error: {ex}");
        }
    }

    public static void ApplyResolutionLive()
    {
        if (EngineSettings.Singleton == null || Renderer.Singleton == null)
            return;

        Vector2 newRes = AspectConfig.CurrentResolution;
        EngineSettings.Singleton.GameResolution = newRes;
        int w = (int)newRes.X;
        int h = (int)newRes.Y;

        _log.Info($"[MarvelAspectMod] Applying resolution live: {w}x{h}");

        GraphicsDevice gd = Renderer.Singleton.GraphicsDevice;

        // 1. Update backbuffer & viewport
        Renderer.Singleton.SetBackBuffer();
        Renderer.Singleton.SetViewport();

        // 2. Recreate ContextManager render targets, viewport, and projection
        if (gd != null)
        {
            RecreateStaticRT(_cmPostRT, gd, w, h, DepthFormat.Depth24, RenderTargetUsage.PreserveContents);
            RecreateStaticRT(_cmDisplayRT, gd, w, h, DepthFormat.Depth24, RenderTargetUsage.PreserveContents);
            _cmViewport?.SetValue(null, new Viewport(0, 0, w, h));
            Matrix proj = Matrix.CreateOrthographicOffCenter(0f, w, h, 0f, 0f, 1f) * Matrix.CreateScale(1f, 1f, -1f);
            _cmProjection?.SetValue(null, proj);

            // 3. Recreate Scene2d static HUD & Wipe render target arrays
            RecreateStaticRTArray(_s2dHudViews, gd, w, h);
            RecreateStaticRTArray(_s2dWipeViews, gd, w, h);

            // 4. Recreate MenuContext.SecondaryTarget if already allocated
            if (_mcSecondaryTarget != null && _mcSecondaryTarget.GetValue(null) is RenderTarget2D oldSec)
            {
                try { oldSec.Dispose(); } catch { }
                var newSec = new RenderTarget2D(gd, w, h);
                _mcSecondaryTarget.SetValue(null, newSec);
            }
        }

        // 5. Update active Scene2d cameras
        if (Scene2d.Active?.GameCameras != null)
        {
            foreach (GameCamera2d cam in Scene2d.Active.GameCameras)
            {
                if (cam != null)
                {
                    cam.SetScreenSize(newRes);
                    cam.ForceReset = true;
                }
            }
        }

        // 6. Re-anchor all live MenuContexts' ButtonDisplay
        ForEachAlive(_trackedContexts, UpdateMenuContextButtonDisplay);

        // 7. Re-adapt all live GameMenus
        ForEachAlive(_trackedMenus, MenuLayoutAdapter.Apply);

        // 8. Notify Game.exe-level hooks (MainHUD, Options, CameraBlockTriggers, etc.)
        OnResolutionChanged?.Invoke();
    }

    private static void RecreateStaticRT(FieldInfo field, GraphicsDevice gd, int w, int h, DepthFormat depth, RenderTargetUsage usage)
    {
        if (field == null) return;
        if (field.GetValue(null) is RenderTarget2D oldRt)
        {
            try { oldRt.Dispose(); } catch { }
        }
        var rt = new RenderTarget2D(gd, w, h, mipMap: false, SurfaceFormat.Color, depth, 0, usage);
        field.SetValue(null, rt);
    }

    private static void RecreateStaticRTArray(FieldInfo field, GraphicsDevice gd, int w, int h)
    {
        if (field == null) return;
        if (field.GetValue(null) is RenderTarget2D[] arr)
        {
            for (int i = 0; i < arr.Length; i++)
            {
                if (arr[i] != null)
                {
                    try { arr[i].Dispose(); } catch { }
                    arr[i] = new RenderTarget2D(gd, w, h, mipMap: false, SurfaceFormat.Color, DepthFormat.Depth24, 0, RenderTargetUsage.PreserveContents);
                }
            }
        }
    }

    private static void UpdateMenuContextButtonDisplay(MenuContext ctx)
    {
        try
        {
            if (_mcButtonDisplay?.GetValue(ctx) is ButtonDisplay bd && _bdOrigin != null && _bdOrigin.CanWrite)
            {
                _bdOrigin.SetValue(bd, EngineSettings.Singleton.GameResolution + new Vector2(-9f, -9f));
            }
        }
        catch { }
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

    private static void ForEachAlive<T>(List<WeakReference<T>> list, Action<T> action) where T : class
    {
        for (int i = list.Count - 1; i >= 0; i--)
        {
            if (!list[i].TryGetTarget(out T target))
            {
                list.RemoveAt(i);
            }
            else
            {
                action(target);
            }
        }
    }
}
