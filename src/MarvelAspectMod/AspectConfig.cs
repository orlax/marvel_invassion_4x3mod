using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using NLog;

namespace MarvelAspectMod;

public enum AspectMode
{
    Auto = 0,
    Widescreen16x9 = 1,
    Classic4x3 = 2,
    PocketDMG = 3
}

public static class AspectConfig
{
    private static readonly Logger _log = LogManager.GetCurrentClassLogger();

    public const float BaseWidth = 480f;
    public const float BaseHeight = 270f;

    public const float Width16x9 = 480f;
    public const float Width4x3 = 360f;
    public const float WidthPocketDMG = 310f; // 310x270 * 4 = 1240x1080 exact integer scale!

    private static bool _loaded;

    public static AspectMode Mode { get; private set; } = AspectMode.Auto;
    public static int CustomWidth { get; private set; } = 0;

    /// <summary>
    /// The resolved effective mode after Auto-detection.
    /// </summary>
    public static AspectMode EffectiveMode { get; private set; } = AspectMode.Widescreen16x9;

    public static Vector2 CurrentResolution { get; private set; } = new Vector2(BaseWidth, BaseHeight);

    public static bool IsNarrowMode => CurrentResolution.X < BaseWidth - 0.5f;

    public static string ConfigPath =>
        Path.Combine(AppDomain.CurrentDomain.BaseDirectory ?? ".", "aspect_mode.cfg");

    public static void EnsureLoaded(GraphicsDevice graphicsDevice = null)
    {
        if (!_loaded)
        {
            Load();
        }
        Resolve(graphicsDevice);
    }

    public static void Load()
    {
        _loaded = true;
        try
        {
            string path = ConfigPath;
            if (!File.Exists(path))
            {
                Mode = AspectMode.Auto;
                CustomWidth = 0;
                Save();
                return;
            }

            foreach (string rawLine in File.ReadAllLines(path))
            {
                string line = rawLine.Trim();
                if (string.IsNullOrEmpty(line) || line.StartsWith("#") || line.StartsWith(";"))
                    continue;

                int eq = line.IndexOf('=');
                if (eq <= 0) continue;

                string key = line.Substring(0, eq).Trim();
                string val = line.Substring(eq + 1).Trim();

                if (key.Equals("Mode", StringComparison.OrdinalIgnoreCase))
                {
                    Mode = ParseMode(val);
                }
                else if (key.Equals("CustomWidth", StringComparison.OrdinalIgnoreCase))
                {
                    if (int.TryParse(val, out int cw) && cw >= 240 && cw <= 640)
                        CustomWidth = cw;
                    else
                        CustomWidth = 0;
                }
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[MarvelAspectMod] Failed to load aspect_mode.cfg: {ex.Message}");
        }
    }

    public static void Save()
    {
        try
        {
            string modeStr = Mode switch
            {
                AspectMode.Widescreen16x9 => "16:9",
                AspectMode.Classic4x3 => "4:3",
                AspectMode.PocketDMG => "PocketDMG",
                _ => "Auto"
            };

            string content =
                "# Marvel Cosmic Invasion - Aspect Ratio Mod Configuration\n" +
                "# Modes:\n" +
                "#   Auto       - Automatically picks PocketDMG (310x270) on 1240x1080/square displays,\n" +
                "#                4:3 (360x270) on 4:3 displays, or 16:9 (480x270) on widescreen displays.\n" +
                "#   16:9       - Native 480x270 widescreen\n" +
                "#   4:3        - 360x270 classic 4:3 (4x = 1440x1080)\n" +
                "#   PocketDMG  - 310x270 exact 4x integer scale for AYANEO Pocket DMG (1240x1080)\n" +
                $"Mode = {modeStr}\n" +
                "\n" +
                "# Optional: set CustomWidth (240..640) to override horizontal pixel width (0 = disabled)\n" +
                $"CustomWidth = {CustomWidth}\n";

            File.WriteAllText(ConfigPath, content);
        }
        catch (Exception ex)
        {
            _log.Warn($"[MarvelAspectMod] Failed to save aspect_mode.cfg: {ex.Message}");
        }
    }

    public static void SetMode(AspectMode mode, GraphicsDevice graphicsDevice = null)
    {
        Mode = mode;
        CustomWidth = 0;
        _loaded = true;
        Resolve(graphicsDevice);
        Save();
    }

    public static void Resolve(GraphicsDevice graphicsDevice = null)
    {
        if (CustomWidth >= 240 && CustomWidth <= 640)
        {
            EffectiveMode = Mode;
            CurrentResolution = new Vector2(CustomWidth, BaseHeight);
            _log.Info($"[MarvelAspectMod] Using custom resolution: {CurrentResolution.X}x{CurrentResolution.Y}");
            return;
        }

        AspectMode resolved = Mode;
        if (resolved == AspectMode.Auto)
        {
            resolved = DetectDisplayAspectMode(graphicsDevice);
        }

        EffectiveMode = resolved;
        float w = resolved switch
        {
            AspectMode.Classic4x3 => Width4x3,
            AspectMode.PocketDMG => WidthPocketDMG,
            _ => Width16x9
        };

        CurrentResolution = new Vector2(w, BaseHeight);
        _log.Info($"[MarvelAspectMod] Mode={Mode}, Effective={EffectiveMode}, Resolution={CurrentResolution.X}x{CurrentResolution.Y}");
    }

    private static AspectMode DetectDisplayAspectMode(GraphicsDevice graphicsDevice)
    {
        try
        {
            if (graphicsDevice?.Adapter?.CurrentDisplayMode != null)
            {
                int dw = graphicsDevice.Adapter.CurrentDisplayMode.Width;
                int dh = graphicsDevice.Adapter.CurrentDisplayMode.Height;
                if (dw > 0 && dh > 0)
                {
                    float aspect = (float)dw / dh;
                    _log.Info($"[MarvelAspectMod] Detected display: {dw}x{dh} (aspect {aspect:0.000})");
                    // Pocket DMG is 1240x1080 (aspect 1.148), 1:1 is 1.000
                    if (aspect <= 1.22f)
                        return AspectMode.PocketDMG;
                    // 4:3 is 1.333, 5:4 is 1.250
                    if (aspect <= 1.45f)
                        return AspectMode.Classic4x3;
                    return AspectMode.Widescreen16x9;
                }
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"[MarvelAspectMod] Display detection failed: {ex.Message}");
        }
        return AspectMode.Widescreen16x9;
    }

    private static AspectMode ParseMode(string val)
    {
        if (string.IsNullOrEmpty(val)) return AspectMode.Auto;
        string v = val.Trim().ToLowerInvariant().Replace(" ", "").Replace("_", "").Replace("-", "");
        return v switch
        {
            "16:9" or "16x9" or "widescreen" or "480" => AspectMode.Widescreen16x9,
            "4:3" or "4x3" or "classic" or "360" => AspectMode.Classic4x3,
            "pocketdmg" or "dmg" or "31:27" or "310" or "1240x1080" => AspectMode.PocketDMG,
            _ => AspectMode.Auto
        };
    }

    public static string GetModeDisplayName(AspectMode mode) => mode switch
    {
        AspectMode.Auto => "AUTO",
        AspectMode.Widescreen16x9 => "16:9 (480P)",
        AspectMode.Classic4x3 => "4:3 (360)",
        AspectMode.PocketDMG => "POCKET DMG",
        _ => "AUTO"
    };
}
