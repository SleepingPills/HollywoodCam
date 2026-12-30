using System.Reflection;
using EFT;
using EFT.Animations;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace HollywoodCam.Patches;

/// <summary>
///     The local player from the start of the game world until it dies or is disposed, for patches that run for every player
///     and bot. A pointer compare instead of a chain of game calls through GameWorld.MainPlayer.
/// </summary>
internal static class LocalPlayer
{
    // Held as an object, not just its pointer, so the address cannot be reused while it is compared against
    private static Player _player;

    // The player's root, everything on the body or in the hands is below it
    public static Transform Root { get; private set; }

    // Player._markers, the hand IK markers. The array is created with the player and only its elements change.
    public static Il2CppReferenceArray<Transform> Markers { get; private set; }

    // Assigned once, while the player is being created
    private static ProceduralWeaponAnimation _weaponAnimation;

    public static bool Is(Player player)
    {
        return _player is not null && player is not null && player.Pointer == _player.Pointer;
    }

    public static bool IsWeaponAnimation(ProceduralWeaponAnimation weaponAnimation)
    {
        return _weaponAnimation is not null && weaponAnimation is not null && weaponAnimation.Pointer == _weaponAnimation.Pointer;
    }

    public static void Set(Player player)
    {
        _player = player;
        Root = player.transform;
        Markers = player._markers;
        _weaponAnimation = player.ProceduralWeaponAnimation;
    }

    public static void Clear(Player player)
    {
        if (!Is(player))
            return;

        _player = null;
        Root = null;
        Markers = null;
        _weaponAnimation = null;
    }
}

public class GameWorldStartedPostfixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(GameWorld).GetMethod(nameof(GameWorld.OnGameStarted));
    }

    [PatchPostfix]
    // ReSharper disable once InconsistentNaming
    public static void Postfix(GameWorld __instance)
    {
        Plugin.ApplyHardSettings();

        var localPlayer = __instance.MainPlayer;
        if (localPlayer == null)
        {
            Plugin.LogSource.LogWarning("Game started without a main player, no third person camera");
            return;
        }

        LocalPlayer.Set(localPlayer);

        var tpView = ThirdPersonView.Instance = localPlayer.gameObject.AddComponent<ThirdPersonView>();
        tpView.localPlayer = localPlayer;

        Plugin.LogSource.LogInfo("Third Person Camera & Player Initialized");
    }
}

public class PlayerDisposePrefixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(Player).GetMethod(nameof(Player.Dispose));
    }

    [PatchPrefix]
    // ReSharper disable once InconsistentNaming
    public static void Prefix(Player __instance)
    {
        if (!__instance.IsYourPlayer)
            return;

        LocalPlayer.Clear(__instance);

        // Already destroyed, and the view with it. Reading gameObject would throw, and the game's own method would not run.
        if (__instance == null)
            return;

        var tpView = __instance.gameObject.GetComponent<ThirdPersonView>();
        if (tpView == null) return;

        if (ThirdPersonView.Instance == tpView)
            ThirdPersonView.Instance = null;
        Object.DestroyImmediate(tpView);
        Plugin.LogSource.LogInfo("Player.Dispose: ThirdPersonView destroyed successfully");
    }
}

public class PlayerOnDeadPrefixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(Player).GetMethod(nameof(Player.OnDead));
    }

    [PatchPrefix]
    // ReSharper disable once InconsistentNaming
    public static void Prefix(Player __instance)
    {
        if (!__instance.IsYourPlayer)
            return;

        LocalPlayer.Clear(__instance);

        // Already destroyed, and the view with it. Reading gameObject would throw, and the game's own method would not run.
        if (__instance == null)
            return;

        var tpView = __instance.gameObject.GetComponent<ThirdPersonView>();
        if (tpView == null) return;

        if (ThirdPersonView.Instance == tpView)
            ThirdPersonView.Instance = null;
        Object.DestroyImmediate(tpView);
        Plugin.LogSource.LogInfo("Player.OnDead: ThirdPersonView destroyed successfully");
    }
}