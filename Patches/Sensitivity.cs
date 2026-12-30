using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.Settings;
using SPTushonka.Reflection.Patching;

namespace HollywoodCam.Patches;

public class FirearmControllerUpdateSensitivityPrefixPatchPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(Player.FirearmController).GetMethod(nameof(Player.FirearmController.UpdateSensitivity));
    }

    [PatchPrefix]
    // ReSharper disable once InconsistentNaming
    public static bool Prefix(Player.FirearmController __instance)
    {
        var localPlayer = Singleton<GameWorld>.Instance?.MainPlayer;

        if (localPlayer == null || __instance != localPlayer.HandsController)
            return true;

        if (localPlayer.PointOfView != EPointOfView.ThirdPerson || !__instance.IsAiming) return true;

        __instance._aimingSens = Singleton<SettingsManager>.Instance.Control.Settings.MouseAimingSensitivity * Plugin.AdsThirdPersonSensitivity.Value;
        return false;
    }
}