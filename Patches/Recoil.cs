using System.Reflection;
using EFT;
using EFT.Animations;
using SPTushonka.Reflection.Patching;

namespace HollywoodCam.Patches;

/*
 * The shoulder recoil push (ShoulderRecoilPoser). Both hooks are non-virtual and neither is overridden or patched by
 * Fika, but both run for every bot and every Fika remote player, so each checks for the local player before anything
 * else.
 */

/// <summary>
///     The signal: every firearm shot the game gives recoil to (rifles, shotguns, launchers, flares, rockets) comes
///     through here, from FirearmController.ManualLateUpdate at the end of VisualPass, with that shot's recoil already
///     computed. Melee and grenades never do.
/// </summary>
public class ProceduralWeaponAnimationShootPostfixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(ProceduralWeaponAnimation).GetMethod(nameof(ProceduralWeaponAnimation.Shoot));
    }

    [PatchPostfix]
    // ReSharper disable once InconsistentNaming
    public static void Postfix(ProceduralWeaponAnimation __instance, float str)
    {
        // The view first, it is the only consumer. This runs for every shot of every bot.
        var view = ThirdPersonView.Instance;
        if (view is null || !LocalPlayer.IsWeaponAnimation(__instance))
            return;

        // Shoot itself does nothing with the shooting mask off, so neither does the push
        if ((__instance.Mask & EProceduralAnimationMask.Shooting) == 0)
            return;

        if (view != null)
            view.OnShotFired(__instance, str);
    }
}

/// <summary>
///     The write point: VisualPass's full path queues the player's arm IK here, after the hands object is placed at the
///     ribcage and the upper arms are pinned to the hands rig. The game solves the queue at the end of the player's
///     LateUpdate, from the bones and markers as they are then, and puts the hands onto the weapon.
///     _firstPersonRightHand is set just before; below 1 the game moves the weapon to the right palm after the IK.
/// </summary>
public class PlayerEnqueueLocalSceneIkPlayerPrefixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(Player).GetMethod(nameof(Player.EnqueueLocalSceneIkPlayer));
    }

    [PatchPrefix]
    public static void Prefix(Player player)
    {
        // The static first: every bot comes through here, and Fika's remote players from their own visual pass
        if (!LocalVisualPass.Running || !LocalPlayer.Is(player))
            return;

        var view = ThirdPersonView.Instance;
        if (view != null)
            view.OnArmIkStarting(player._firstPersonRightHand, LocalPlayer.Markers);
    }
}
