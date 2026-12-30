using System.Reflection;
using EFT;
using EFT.InputSystem;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace HollywoodCam.Patches;

/*
 * Free aim: the mouse turns the camera rig and the player is turned to follow it (see ThirdPersonView.IsCapturingLook).
 *
 * The delta is substituted inside the game's own mouse look Player.Rotate call rather than calling Rotate a second time:
 * a second call per frame would reset PreviousRotation and skew the rotation speed tracking that feeds sprint speed and
 * turn sounds.
 *
 * Free look orbit: while the game's free look key is held the mouse feeds the look axes instead of the turn axes, and
 * TranslateAxes hands those to Player.Look (the head). The same values orbit the camera (ThirdPersonView.OnFreeLookInput).
 * Releasing the key sends ECommand.ResetLookDirection to TranslateCommand; that is where the orbit is let go to return.
 */
public static class LookInput
{
    // Set while MoveInputTranslator dispatches the local player's axes, so only the mouse look Rotate call is touched
    public static bool LocalDispatch;

    // Set by the Rotate prefix when it replaced the delta, tells the postfix to reconcile
    public static bool Substituted;

    // Player._lastMovement before a substituted call whose only content was a convergence correction; NaN when the
    // player's own mouse moved and the game's stamp stands
    public static float RestoreLastMovement = float.NaN;
}

public class MoveInputTranslatorTranslateAxesPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(MoveInputTranslator).GetMethod(nameof(MoveInputTranslator.TranslateAxes));
    }

    [PatchPrefix]
    // ReSharper disable once InconsistentNaming
    public static void Prefix(MoveInputTranslator __instance, ref Il2CppStructArray<float> axes)
    {
        var view = ThirdPersonView.Instance;
        LookInput.LocalDispatch = view != null && LocalPlayer.Is(__instance._controller);

        if (!LookInput.LocalDispatch || axes == null || axes.Length <= (int)EAxis.LookY)
            return;

        // Free look orbit. Signed exactly as TranslateAxes passes them to Player.Look (and the turn axes to Rotate), and
        // left in place: Look runs before the IsAxesIgnored check and keeps turning the head.
        view.OnFreeLookInput(new Vector2(__instance._xDirection * axes[(int)EAxis.LookX], __instance._yDirection * axes[(int)EAxis.LookY]));
    }

    [PatchFinalizer]
    public static void Finalizer()
    {
        // Always, so a throw inside TranslateAxes or Rotate cannot leave the scope open for other Rotate callers
        LookInput.LocalDispatch = false;
        LookInput.Substituted = false;
        LookInput.RestoreLastMovement = float.NaN;
    }
}

// The command rather than Player.ResetLookDirection it stands for: that one is compiled into its callers, so a patch on it
// never runs. Its other callers (the narrate and cutscene screens closing) are therefore not seen here.
public class MoveInputTranslatorTranslateCommandPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(MoveInputTranslator).GetMethod(nameof(MoveInputTranslator.TranslateCommand));
    }

    [PatchPostfix]
    // ReSharper disable once InconsistentNaming
    public static void Postfix(MoveInputTranslator __instance, ECommand command)
    {
        if (command != ECommand.ResetLookDirection)
            return;

        var view = ThirdPersonView.Instance;
        if (view == null || !LocalPlayer.Is(__instance._controller))
            return;

        view.OnFreeLookReset();
    }
}

public class PlayerRotatePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(Player).GetMethod(nameof(Player.Rotate));
    }

    [PatchPrefix]
    // ReSharper disable InconsistentNaming
    public static void Prefix(Player __instance, ref Vector2 deltaRotation, ref bool ignoreClamp)
    {
        // Runs for every bot every frame, the static flag keeps the common case to a single branch
        if (!LookInput.LocalDispatch)
            return;

        var view = ThirdPersonView.Instance;
        if (view == null || !LocalPlayer.Is(__instance) || !view.IsCapturingLook)
            return;

        if (!view.OnLookInput(deltaRotation, out var aimDelta, out var hadInput))
            return;

        // The view already scaled and clamped the input exactly as the state would have
        deltaRotation = aimDelta;
        ignoreClamp = true;
        LookInput.Substituted = true;

        // Rotate stamps _lastMovement for any non-zero delta, and with convergence there is a small correction almost
        // every frame. That stamp feeds MovementIdlingTime (the weapon idle animation), so undo it unless the mouse moved.
        LookInput.RestoreLastMovement = hadInput ? float.NaN : __instance._lastMovement;
    }

    [PatchPostfix]
    // ReSharper disable once InconsistentNaming
    public static void Postfix(Player __instance)
    {
        if (!LookInput.Substituted)
            return;

        LookInput.Substituted = false;

        if (!float.IsNaN(LookInput.RestoreLastMovement))
        {
            __instance._lastMovement = LookInput.RestoreLastMovement;
            LookInput.RestoreLastMovement = float.NaN;
        }

        var view = ThirdPersonView.Instance;
        if (view == null || !LocalPlayer.Is(__instance))
            return;

        view.OnLookApplied();
    }
}
