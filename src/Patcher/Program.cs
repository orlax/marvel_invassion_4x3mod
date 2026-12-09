using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace ApplyMod;

internal static class Program
{
    private const string BackupFolderName = "backup_original";
    private const string ModDllName = "MarvelAspectMod.dll";
    private const string ConfigFileName = "aspect_mode.cfg";

    private static int Main(string[] args)
    {
        Console.WriteLine("================================================================");
        Console.WriteLine("  Marvel Cosmic Invasion - 4:3 & Pocket DMG Aspect Ratio Mod");
        Console.WriteLine("================================================================\n");

        bool uninstall = false;
        string? explicitGameDir = null;

        foreach (string arg in args)
        {
            if (arg.Equals("--help", StringComparison.OrdinalIgnoreCase) || arg.Equals("-h", StringComparison.OrdinalIgnoreCase))
            {
                PrintUsage();
                return 0;
            }
            if (arg.Equals("--uninstall", StringComparison.OrdinalIgnoreCase) || arg.Equals("-u", StringComparison.OrdinalIgnoreCase))
            {
                uninstall = true;
            }
            else if (!arg.StartsWith("-"))
            {
                explicitGameDir = arg;
            }
        }

        string? gameDir = ResolveGameDir(explicitGameDir);
        if (gameDir == null)
        {
            Console.Error.WriteLine("ERROR: Could not find Game.exe and ParisEngine.dll.");
            Console.Error.WriteLine("Place ApplyMod next to Game.exe, or pass the game folder path:");
            Console.Error.WriteLine("  ApplyMod \"/path/to/MarvelCosmicInvasion\"");
            return 1;
        }

        Console.WriteLine($"Game folder: {gameDir}");

        try
        {
            if (uninstall)
            {
                return Uninstall(gameDir);
            }
            else
            {
                return Install(gameDir);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"\nERROR: {ex.Message}");
            return 1;
        }
    }

    private static int Install(string gameDir)
    {
        string? modDllSource = FindModDll(gameDir);
        if (modDllSource == null)
        {
            Console.Error.WriteLine($"ERROR: Could not find {ModDllName}.");
            Console.Error.WriteLine($"Make sure {ModDllName} is in the same folder as ApplyMod (or inside the game folder).");
            return 1;
        }

        string backupDir = Path.Combine(gameDir, BackupFolderName);
        Directory.CreateDirectory(backupDir);

        string gameParis = Path.Combine(gameDir, "ParisEngine.dll");
        string gameExe = Path.Combine(gameDir, "Game.exe");
        string backupParis = Path.Combine(backupDir, "ParisEngine.dll");
        string backupExe = Path.Combine(backupDir, "Game.exe");

        // Create original backups if they don't exist yet
        EnsureBackup(gameParis, backupParis, "ParisEngine.dll");
        EnsureBackup(gameExe, backupExe, "Game.exe");

        // Copy MarvelAspectMod.dll into game folder if needed
        string gameModDll = Path.Combine(gameDir, ModDllName);
        if (!Path.GetFullPath(modDllSource).Equals(Path.GetFullPath(gameModDll), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(modDllSource, gameModDll, overwrite: true);
            Console.WriteLine($"Copied {ModDllName} -> {gameDir}");
        }

        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(gameDir);
        resolver.AddSearchDirectory(backupDir);
        resolver.AddSearchDirectory(AppContext.BaseDirectory);
        resolver.AddSearchDirectory(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory());

        using var modAsm = AssemblyDefinition.ReadAssembly(gameModDll, new ReaderParameters { AssemblyResolver = resolver });

        string tmpParis = Path.Combine(gameDir, "ParisEngine.dll.tmp");
        string tmpExe = Path.Combine(gameDir, "Game.exe.tmp");

        PatchParisEngine(backupParis, tmpParis, modAsm, resolver);
        PatchGameExe(backupExe, tmpExe, modAsm, resolver);

        File.Move(tmpParis, gameParis, overwrite: true);
        File.Move(tmpExe, gameExe, overwrite: true);

        // Write default config only if user doesn't already have one
        string cfgPath = Path.Combine(gameDir, ConfigFileName);
        if (!File.Exists(cfgPath))
        {
            WriteDefaultConfig(cfgPath);
            Console.WriteLine($"\nCreated default {ConfigFileName} (Mode = Auto).");
        }
        else
        {
            Console.WriteLine($"\nKept existing {ConfigFileName}.");
        }

        Console.WriteLine("\nSUCCESS! Mod installed.");
        Console.WriteLine("You can switch between Auto, 16:9, 4:3, and Pocket DMG in-game under Options -> ASPECT RATIO,");
        Console.WriteLine($"or by editing {ConfigFileName}.");
        Console.WriteLine($"Original files backed up in: {backupDir}");
        return 0;
    }

    private static int Uninstall(string gameDir)
    {
        string backupDir = Path.Combine(gameDir, BackupFolderName);
        string backupParis = Path.Combine(backupDir, "ParisEngine.dll");
        string backupExe = Path.Combine(backupDir, "Game.exe");

        if (!File.Exists(backupParis) || !File.Exists(backupExe))
        {
            Console.Error.WriteLine($"ERROR: Backups not found in {backupDir}. Cannot uninstall automatically.");
            Console.Error.WriteLine("You can verify game files via Steam to restore original binaries.");
            return 1;
        }

        File.Copy(backupParis, Path.Combine(gameDir, "ParisEngine.dll"), overwrite: true);
        File.Copy(backupExe, Path.Combine(gameDir, "Game.exe"), overwrite: true);

        string gameModDll = Path.Combine(gameDir, ModDllName);
        if (File.Exists(gameModDll))
        {
            File.Delete(gameModDll);
        }

        Console.WriteLine("SUCCESS! Restored original ParisEngine.dll and Game.exe and removed MarvelAspectMod.dll.");
        return 0;
    }

    private static void EnsureBackup(string livePath, string backupPath, string label)
    {
        if (File.Exists(backupPath))
        {
            Console.WriteLine($"Using existing original backup: {backupPath}");
            return;
        }

        if (IsAlreadyPatched(livePath))
        {
            throw new Exception(
                $"{label} appears to already be patched, but no backup exists in {BackupFolderName}/. " +
                "Please restore the original file (e.g., via Steam Verify Integrity) before re-patching.");
        }

        File.Copy(livePath, backupPath, overwrite: false);
        Console.WriteLine($"Backed up original {label} -> {backupPath}");
    }

    private static bool IsAlreadyPatched(string assemblyPath)
    {
        try
        {
            using var asm = AssemblyDefinition.ReadAssembly(assemblyPath);
            return asm.MainModule.AssemblyReferences.Any(r =>
                r.Name.Equals("MarvelAspectMod", StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return false;
        }
    }

    private static string GetExecutableDir()
    {
        return Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
    }

    private static string? ResolveGameDir(string? explicitDir)
    {
        if (!string.IsNullOrEmpty(explicitDir))
        {
            string full = Path.GetFullPath(explicitDir);
            return HasGameFiles(full) ? full : null;
        }

        string cwd = Directory.GetCurrentDirectory();
        if (HasGameFiles(cwd)) return cwd;

        string exeDir = GetExecutableDir();
        if (HasGameFiles(exeDir)) return exeDir;

        return null;
    }

    private static bool HasGameFiles(string dir)
    {
        return Directory.Exists(dir)
            && File.Exists(Path.Combine(dir, "Game.exe"))
            && File.Exists(Path.Combine(dir, "ParisEngine.dll"));
    }

    private static string? FindModDll(string gameDir)
    {
        string exeDir = GetExecutableDir();
        string[] candidates =
        {
            Path.Combine(exeDir, ModDllName),
            Path.Combine(Directory.GetCurrentDirectory(), ModDllName),
            Path.Combine(gameDir, ModDllName),
            Path.Combine(AppContext.BaseDirectory, ModDllName),
            Path.Combine(exeDir, "..", "MarvelAspectMod", "bin", "Release", "net47", ModDllName)
        };

        return candidates.FirstOrDefault(File.Exists);
    }

    private static void PatchParisEngine(string srcPath, string dstPath, AssemblyDefinition modAsm, IAssemblyResolver resolver)
    {
        Console.WriteLine("\nPatching ParisEngine.dll...");
        using var asm = AssemblyDefinition.ReadAssembly(srcPath, new ReaderParameters { AssemblyResolver = resolver });
        var module = asm.MainModule;

        var hooksType = modAsm.MainModule.GetType("MarvelAspectMod.AspectModHooks")
            ?? throw new Exception("Could not find MarvelAspectMod.AspectModHooks");

        InjectPrefix(
            FindMethod(module, "Paris.Engine.Graphics.Renderer", "Init", 0),
            module.ImportReference(FindMethod(hooksType, "OnRendererInitBefore", 1)),
            passArgsCount: 0);

        InjectPrefix(
            FindMethod(module, "Paris.Engine.Context.ContextManager", "Init", 0),
            module.ImportReference(FindMethod(hooksType, "OnContextManagerInitBefore", 1)),
            passArgsCount: 0);

        var onMenuReady = module.ImportReference(FindMethod(hooksType, "OnGameMenuReady", 1));
        InjectPostfix(FindMethod(module, "Paris.Engine.Menu.GameMenu", "Init", 0), onMenuReady, passArgsCount: 0);
        InjectPostfix(FindMethod(module, "Paris.Engine.Menu.GameMenu", "Reset", 0), onMenuReady, passArgsCount: 0);

        var onCtxReady = module.ImportReference(FindMethod(hooksType, "OnMenuContextReady", 1));
        InjectPostfix(FindMethod(module, "Paris.Engine.Menu.MenuContext", "Init", 0), onCtxReady, passArgsCount: 0);
        InjectPostfix(FindMethod(module, "Paris.Engine.Menu.MenuContext", "Reset", 0), onCtxReady, passArgsCount: 0);

        var onCutsceneInit = module.ImportReference(FindMethod(hooksType, "OnCutscenePlayerInit", 1));
        InjectPostfix(FindMethod(module, "Paris.Engine.Cutscenes.CutscenePlayer", "Init", 0), onCutsceneInit, passArgsCount: 0);
        var onCutsceneRender = module.ImportReference(FindMethod(hooksType, "OnCutsceneRenderBefore", 1));
        InjectPrefix(FindMethod(module, "Paris.Engine.Cutscenes.Cutscene", "Render", 2), onCutsceneRender, passArgsCount: 0);

        asm.Write(dstPath);
    }

    private static void PatchGameExe(string srcPath, string dstPath, AssemblyDefinition modAsm, IAssemblyResolver resolver)
    {
        Console.WriteLine("\nPatching Game.exe...");
        using var asm = AssemblyDefinition.ReadAssembly(srcPath, new ReaderParameters { AssemblyResolver = resolver });
        var module = asm.MainModule;

        var gameHooksType = modAsm.MainModule.GetType("MarvelAspectMod.GameAspectHooks")
            ?? throw new Exception("Could not find MarvelAspectMod.GameAspectHooks");

        InjectPostfix(
            FindMethod(module, "Paris.Game.Camera.BeatEmUpCamera", "UpdateTargetPosition", 2),
            module.ImportReference(FindMethod(gameHooksType, "OnBeatEmUpCameraUpdateTarget", 3)),
            passArgsCount: 2);

        InjectPostfix(
            FindMethod(module, "Paris.Game.Menu.Options", "SetupOptions", 2),
            module.ImportReference(FindMethod(gameHooksType, "OnOptionsSetup", 3)),
            passArgsCount: 2);

        var onHudReady = module.ImportReference(FindMethod(gameHooksType, "OnMainHUDReady", 1));
        InjectPostfix(FindMethod(module, "Paris.Game.HUD.MainHUD", "Init", 0), onHudReady, passArgsCount: 0);
        InjectPostfix(FindMethod(module, "Paris.Game.HUD.MainHUD", "Reset", 0), onHudReady, passArgsCount: 0);

        var onCscReady = module.ImportReference(FindMethod(gameHooksType, "OnCharacterSelectionContainerReady", 1));
        InjectPostfix(FindMethod(module, "Paris.Game.Menu.Control.CharacterSelectionContainer", ".ctor", 2), onCscReady, passArgsCount: 0);

        var onLogoLoad = module.ImportReference(FindMethod(gameHooksType, "OnLogoScreenLoadNextLogo", 1));
        InjectPostfix(FindMethod(module, "Paris.Game.Menu.LogoScreen", "LoadNextLogo", 0), onLogoLoad, passArgsCount: 0);

        asm.Write(dstPath);
    }

    private static MethodDefinition FindMethod(ModuleDefinition module, string typeFullName, string methodName, int paramCount)
    {
        var type = module.GetType(typeFullName)
            ?? throw new Exception($"Type not found: {typeFullName}");
        return FindMethod(type, methodName, paramCount);
    }

    private static MethodDefinition FindMethod(TypeDefinition type, string methodName, int paramCount)
    {
        return type.Methods.FirstOrDefault(x => x.Name == methodName && x.Parameters.Count == paramCount)
            ?? throw new Exception($"Method not found: {type.FullName}::{methodName}({paramCount} params)");
    }

    private static void InjectPrefix(MethodDefinition target, MethodReference hook, int passArgsCount)
    {
        target.Body.SimplifyMacros();
        var il = target.Body.GetILProcessor();
        var first = target.Body.Instructions[0];

        il.InsertBefore(first, il.Create(OpCodes.Ldarg_0));
        for (int i = 1; i <= passArgsCount; i++)
        {
            il.InsertBefore(first, il.Create(OpCodes.Ldarg, target.Parameters[i - 1]));
        }
        il.InsertBefore(first, il.Create(OpCodes.Call, hook));

        target.Body.OptimizeMacros();
        Console.WriteLine($"  [PREFIX ] {target.DeclaringType.Name}.{target.Name} -> {hook.DeclaringType.Name}.{hook.Name}");
    }

    private static void InjectPostfix(MethodDefinition target, MethodReference hook, int passArgsCount)
    {
        target.Body.SimplifyMacros();
        var il = target.Body.GetILProcessor();
        var returns = target.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToList();

        foreach (var ret in returns)
        {
            var firstNew = il.Create(OpCodes.Ldarg_0);
            il.InsertBefore(ret, firstNew);

            for (int i = 1; i <= passArgsCount; i++)
            {
                il.InsertBefore(ret, il.Create(OpCodes.Ldarg, target.Parameters[i - 1]));
            }
            il.InsertBefore(ret, il.Create(OpCodes.Call, hook));

            foreach (var instr in target.Body.Instructions)
            {
                if (instr.Operand == ret)
                {
                    instr.Operand = firstNew;
                }
                else if (instr.Operand is Instruction[] targets)
                {
                    for (int t = 0; t < targets.Length; t++)
                    {
                        if (targets[t] == ret)
                            targets[t] = firstNew;
                    }
                }
            }

            foreach (var eh in target.Body.ExceptionHandlers)
            {
                if (eh.TryEnd == ret) eh.TryEnd = firstNew;
                if (eh.HandlerEnd == ret) eh.HandlerEnd = firstNew;
                if (eh.HandlerStart == ret) eh.HandlerStart = firstNew;
            }
        }

        target.Body.OptimizeMacros();
        Console.WriteLine($"  [POSTFIX] {target.DeclaringType.Name}.{target.Name} ({returns.Count} ret) -> {hook.DeclaringType.Name}.{hook.Name}");
    }

    private static void WriteDefaultConfig(string path)
    {
        string content =
            "# Marvel Cosmic Invasion - Aspect Ratio Mod Configuration\n" +
            "# Modes:\n" +
            "#   Auto       - Automatically picks PocketDMG (310x270) on 1240x1080/square displays,\n" +
            "#                4:3 (360x270) on 4:3 displays, or 16:9 (480x270) on widescreen displays.\n" +
            "#   16:9       - Native 480x270 widescreen\n" +
            "#   4:3        - 360x270 classic 4:3 (4x = 1440x1080)\n" +
            "#   PocketDMG  - 310x270 exact 4x integer scale for AYANEO Pocket DMG (1240x1080)\n" +
            "Mode = Auto\n" +
            "\n" +
            "# Optional: set CustomWidth (240..640) to override horizontal pixel width (0 = disabled)\n" +
            "CustomWidth = 0\n";
        File.WriteAllText(path, content);
    }

    private static void PrintUsage()
    {
        Console.WriteLine("Usage:");
        Console.WriteLine("  ApplyMod [game_folder]             Install / update the mod (backs up originals)");
        Console.WriteLine("  ApplyMod --uninstall [game_folder] Restore original Game.exe & ParisEngine.dll");
        Console.WriteLine("  ApplyMod --help                    Show this help message");
    }
}
