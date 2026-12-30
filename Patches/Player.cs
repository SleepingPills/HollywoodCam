using System;
using System.Reflection;
using EFT;
using RootMotion.FinalIK;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace HollywoodCam.Patches;

/// <summary>
///     Plays the game's third person hit reaction (FinalIK's HitReaction) on the local player's body.
///
///     Player.ShotReactions still arms it on every hit, but its offsets are only applied from the full body solver's
///     pre-update callback, and Player.FBBIKUpdate no longer updates that solver: it queues the body for a batch solve that
///     has no hit reaction in it. So the solver is updated from here, at the point in the frame where FBBIKUpdate used to do
///     it, from a hit until the last curve that hit started has run out. The rest of the time nothing runs.
///
///     Nothing else in the game touches that solver any more, so it has never been initiated before the first hit.
/// </summary>
internal static class HitFlinch
{
    // Non-null while a reaction plays. Held for that long so no wrapper is made per frame.
    private static FullBodyBipedIK _ik;
    private static IKSolverFullBodyBiped _solver;
    private static HitReaction _hitReaction;
    private static float _endsAt;

    // The recoil kicks the game arms with every shot fired, in the same HitReaction. Kept out of these updates: firing
    // while flinching would otherwise kick the body for as long as the flinch lasts and then stop dead.
    private static Il2CppSystem.Collections.Generic.List<HitReaction.HitPoint> _recoil;
    private static Il2CppSystem.Collections.Generic.List<HitReaction.HitPoint> _noRecoil;

    private static bool _warnedNotInitiated;

    public static bool IsPlaying => _solver is not null;

    /// <summary>
    ///     Before the game arms anything for a new hit. In 4.1 the solver ran all the time and used up every curve, seen or
    ///     not. Here a hit point can be left armed without having played: a mine arms them too, or the body was not being
    ///     solved at the time. Such a point is put at its end, or it would play an old hit along with the new one.
    /// </summary>
    public static void BeforeHit(HitReaction hitReaction)
    {
        var now = Time.time;

        // Its last update has not come
        if (IsPlaying && now > _endsAt)
            Stop();

        var isPlaying = IsPlaying;

        foreach (var hitPoint in hitReaction.boneHitPoints)
            Finish(hitPoint);
        foreach (var hitPoint in hitReaction.effectorHitPoints)
            Finish(hitPoint);
        return;

        void Finish(HitReaction.HitPoint hitPoint)
        {
            var length = hitPoint.length;
            if (hitPoint.timer < length && (!isPlaying || now - hitPoint.lastTime >= length))
                hitPoint.timer = length;
        }
    }

    public static void OnHit(Player player, HitReaction hitReaction)
    {
        var ik = player._fbbik;
        var solver = ik != null ? ik.solver : null;
        if (solver == null)
            return;

        var now = Time.time;
        var isPlaying = IsPlaying;
        var duration = 0f;
        var armed = 0;

        foreach (var hitPoint in hitReaction.boneHitPoints)
            Arm(hitPoint);
        foreach (var hitPoint in hitReaction.effectorHitPoints)
            Arm(hitPoint);

        // Not a hit on a body part
        if (armed == 0)
            return;

        _ik = ik;
        _solver = solver;
        _hitReaction = hitReaction;
        _recoil = hitReaction.Recoil;
        _noRecoil ??= new Il2CppSystem.Collections.Generic.List<HitReaction.HitPoint>();
        _endsAt = Mathf.Max(_endsAt, now + duration);

        return;

        void Arm(HitReaction.HitPoint hitPoint)
        {
            // Hit sets the length once and the timer to 0
            var length = hitPoint.length;
            if (length <= 0f || hitPoint.timer > 0f)
                return;

            // A hit point advances by the time since it was last applied. With the solver idle in between, that would skip
            // the whole curve on the first update. While a reaction plays, the updates keep the time themselves.
            if (!isPlaying || now - hitPoint.lastTime >= length)
                hitPoint.lastTime = now;

            armed++;
            duration = Mathf.Max(duration, length);
        }
    }

    public static void Update()
    {
        // One update past the end, so the curves reach their last key
        var isLast = Time.time > _endsAt;

        try
        {
            if (!_solver.initiated && !Initiate())
            {
                Stop();
                return;
            }

            _hitReaction.Recoil = _noRecoil;
            _solver.Update();
        }
        catch (Exception e)
        {
            // Must not reach the game: the rest of the player's visual pass would not run
            Plugin.LogSource.LogError($"Flinch stopped: {e}");
            isLast = true;
        }
        finally
        {
            // Null once stopped, which is before the list was swapped
            if (_hitReaction is not null)
                _hitReaction.Recoil = _recoil;
        }

        if (isLast)
            Stop();
    }

    /// <summary>
    ///     The solver would initiate itself in its first Update, but only after the pre-update callback, where the reaction
    ///     already reads the solver's root. From here, so the pose it measures is the animator's own, as it was in 4.1.
    /// </summary>
    private static bool Initiate()
    {
        var root = _solver.root;
        _solver.Initiate(root != null ? root : _ik.transform);

        var initiated = _solver.initiated;
        if (!initiated && !_warnedNotInitiated)
        {
            // Tried again on every hit
            _warnedNotInitiated = true;
            Plugin.LogSource.LogWarning("Flinch: the full body solver could not be initiated, no hit reaction");
        }

        return initiated;
    }

    /// <summary>
    ///     Lets go of a reaction whose player went away before it finished.
    /// </summary>
    public static void StopIfOverdue()
    {
        if (Time.time > _endsAt + 1f)
            Stop();
    }

    private static void Stop()
    {
        _ik = null;
        _solver = null;
        _hitReaction = null;
        _recoil = null;
        _endsAt = 0f;
    }
}

public class PlayerShotReactionsPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(Player).GetMethod(nameof(Player.ShotReactions));
    }

    [PatchPrefix]
    // ReSharper disable once InconsistentNaming
    public static void Prefix(Player __instance)
    {
        if (!LocalPlayer.Is(__instance))
            return;

        var hitReaction = __instance.HitReaction;
        if (hitReaction != null)
            HitFlinch.BeforeHit(hitReaction);
    }

    [PatchPostfix]
    // ReSharper disable once InconsistentNaming
    public static void Postfix(Player __instance)
    {
        if (!__instance.IsYourPlayer)
            return;

        // We just loop through here and manually molest the HitPoint.force for each hitpoint in the recoil list. This should allow us to rotate & amplify the force
        var flinchScale = Plugin.FlinchScale.Value;
        var hitReaction = __instance.HitReaction;
        if (hitReaction == null)
            return;

        foreach (var hitPoint in hitReaction.boneHitPoints)
        {
            hitPoint.force *= flinchScale;
        }

        foreach (var hitPoint in hitReaction.effectorHitPoints)
        {
            hitPoint.force *= flinchScale;
        }

        // The game only arms the reaction in third person
        if (LocalPlayer.Is(__instance) && __instance.PointOfView == EPointOfView.ThirdPerson)
            HitFlinch.OnHit(__instance, hitReaction);
    }
}

/// <summary>
///     Where 4.1 updated the full body solver: before the gait (the FBBIKUpdate postfix), before the hands are placed at the
///     ribcage, and before FBBIKUpdate reads the bones for the batch solve. FBBIKUpdate's one caller is VisualPass, right
///     after the animator has posed the body anew, so what the reaction turns does not add up over frames.
/// </summary>
public class PlayerFBBIKUpdatePrefixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(Player).GetMethod(nameof(Player.FBBIKUpdate));
    }

    [PatchPrefix]
    // ReSharper disable once InconsistentNaming
    public static void Prefix(Player __instance)
    {
        // The static first: this runs for every player and bot, every frame
        if (!HitFlinch.IsPlaying)
            return;

        if (!LocalVisualPass.Running || !LocalPlayer.Is(__instance))
        {
            HitFlinch.StopIfOverdue();
            return;
        }

        // The game's own condition for solving the body
        if ((__instance.EnabledAnimators & Player.EAnimatorMask.FBBIK) != 0)
            HitFlinch.Update();
    }
}

/*
 * Never the Player constructor: Fika's player classes are managed classes registered with the game, and the interop gives
 * such an object its managed handle only after the game's base constructor has returned. A patch on anything that
 * constructor runs throws before the original, which leaves the player with none of its fields set.
 *
 * InitVisuals runs once for every player and bot, called by Player.Init alone. It is not virtual, so Fika's classes come
 * through it too, and it runs before the player is registered with the game world or has anything in its hands.
 */
public class PlayerInitVisualsPostfixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(Player).GetMethod(nameof(Player.InitVisuals));
    }

    [PatchPostfix]
    // ReSharper disable once InconsistentNaming
    public static void Postfix(Player __instance)
    {
        __instance._fbbikCooldown = 4f;

        // Runs for every bot spawned, so only with debug logging on
        if (!Plugin.LoggingEnabled)
            return;

        Plugin.LogSource.LogInfo($"IK Cooldown: {__instance._fbbikCooldown}");
    }
}