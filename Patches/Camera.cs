using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.Animations;
using EFT.CameraControl;
using SPTushonka.Reflection.Patching;

namespace HollywoodCam.Patches;

/*
 * This fvckery doth come as a svrprise.
 *
 * It's needed because:
 * 1. Some deeply nested code that checks that we are in 1st person before showing the ammo counter or fire mode texts.
 * We temporarily make the game believe the local player is in first person, even if it's not.
 * 2. Animation logic around PlayerBones and the thirdPersonAuthority variables have to be tricked that they are in first person so that the hand
 * doesn't go completely haywire during movement and that we can properly do left stance.
 */

public static class PlayerPoVFuckery
{
    public static bool OverridePoV;
}

/*
 * Where the gait weight (GaitPoser) goes on the skeleton: on VisualPass's full path, right after FBBIKUpdate and before the
 * MouseLook call that places the hands object at the ribcage. Only the full path calls FBBIKUpdate, immediately before
 * that MouseLook, so the end of a FBBIKUpdate inside the local player's VisualPass is exactly that point.
 *
 * FBBIKUpdate only registers the full body IK. The game solves it in a batch at the end of the player's LateUpdate, and what
 * it writes then are offsets added to local positions, so the gait's pose stays under them.
 *
 * Hooked on FBBIKUpdate rather than MouseLook because MouseLook is virtual and Fika's FikaPlayer (the local player's class
 * when Fika is installed) overrides it without calling the base, so a patch on Player.MouseLook never runs there.
 */
public static class LocalVisualPass
{
    // The local player's VisualPass is running. Separate from OverridePoV, which is skipped while mounted. The arm IK the
    // pass queues is solved after it, with this already off again.
    public static bool Running;
}

public class PlayerPointOfViewPrefixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(Player).GetProperty(nameof(Player.PointOfView))?.GetGetMethod();
    }

    [PatchPrefix]
    [SuppressMessage("ReSharper", "InconsistentNaming")]
    public static bool Prefix(Player __instance, ref EPointOfView __result)
    {
        if (!PlayerPoVFuckery.OverridePoV || !LocalPlayer.Is(__instance)) return true;

        __result = EPointOfView.FirstPerson;
        return false;
    }
}

public class PlayerVisualPassPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(Player).GetMethod(nameof(Player.VisualPass));
    }

    [PatchPrefix]
    // ReSharper disable once InconsistentNaming
    public static void Prefix(Player __instance)
    {
        if (!LocalPlayer.Is(__instance))
            return;

        LocalVisualPass.Running = true;

        if (__instance.ProceduralWeaponAnimation.IsMountedState)
            return;

        PlayerPoVFuckery.OverridePoV = true;
    }

    [PatchFinalizer]
    public static void Finalizer()
    {
        // Set by the prefix for the local player only, and passes do not nest
        if (!LocalVisualPass.Running)
            return;

        PlayerPoVFuckery.OverridePoV = false;
        LocalVisualPass.Running = false;
    }
}

public class PlayerFBBIKUpdatePostfixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(Player).GetMethod(nameof(Player.FBBIKUpdate));
    }

    [PatchPostfix]
    // ReSharper disable once InconsistentNaming
    public static void Postfix(Player __instance)
    {
        // The static first: this runs for every player and bot
        if (!LocalVisualPass.Running || !LocalPlayer.Is(__instance))
            return;

        var view = ThirdPersonView.Instance;
        if (view != null)
            view.OnBodyIkSolved();
    }
}

public class PlayerCameraControllerLateUpdatePrefixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(PlayerCameraController).GetMethod(nameof(PlayerCameraController.LateUpdate));
    }

    [PatchPrefix]
    // ReSharper disable once InconsistentNaming
    public static void Prefix(PlayerCameraController __instance)
    {
        var tpvInstance = ThirdPersonView.Instance;
        
        if(tpvInstance == null || !LocalPlayer.Is(__instance.Player))
            return;
        
        tpvInstance.UpdateCamera();
    }
}

public class ProceduralWeaponAnimationSetStrategyPrefixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(ProceduralWeaponAnimation).GetMethod(nameof(ProceduralWeaponAnimation.SetStrategy), types: [typeof(IProceduralAnimationStrategy)]);
    }

    [PatchPrefix]
    [SuppressMessage("ReSharper", "InconsistentNaming")]
    public static void Prefix(ProceduralWeaponAnimation __instance, ref IProceduralAnimationStrategy strategy)
    {
        // Not LocalPlayer: that is only set while the view exists, and a strategy set before or after counts too
        var localPlayer = Singleton<GameWorld>.Instance?.MainPlayer;

        if (localPlayer == null || __instance != localPlayer.ProceduralWeaponAnimation)
            return;

        if (strategy is ThirdPersonStrategy)
        {
            // Hijack any attempt at using the shonky builtin 3rd person strategy
            strategy = StaticData.CustomAnimStrategy;
        }
    }
}