using System;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using EFT;
using EFT.CameraControl;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace HollywoodCam.Patches;

/// <summary>
///     The ray the local player last got from PlayerInteractionRayPrefixPatch. The game reads Player.InteractionRay and passes
///     it straight to GameWorld.FindInteractable, which knows nothing about the player, so this is how the cast recognises it.
/// </summary>
internal static class CameraInteractionRay
{
    private static bool _active;
    private static Vector3 _origin;

    // Where the game's own ray starts. Assigned once per player, so read once per player: reading it allocates a wrapper.
    private static Transform _eye;
    private static IntPtr _eyeOwner;

    // How far the camera is from the eye
    public static float EyeDistance => _eye == null ? 0f : Vector3.Distance(_origin, _eye.position);

    public static void Set(Player player, Vector3 origin)
    {
        _active = true;
        _origin = origin;

        if (_eyeOwner == player.Pointer && _eye != null)
            return;

        _eyeOwner = player.Pointer;
        _eye = player._playerLookRaycastTransform;
    }

    public static void Clear()
    {
        _active = false;
    }

    public static bool Is(Ray ray)
    {
        return _active && ray.origin == _origin;
    }
}

[SuppressMessage("ReSharper", "InconsistentNaming")]
public class GameWorldFindInteractablePrefixPatch : ModulePatch
{
    // The camera sits behind the player, so its ray can run into the player's own colliders. A cast ignores what it starts
    // inside of, so stepping just past the hit and casting on gets through them.
    private const float OwnColliderStep = 0.01f;
    private const int MaxOwnColliders = 8;

    // The game compares the hit distance with its loot and door distances, which other mods rewrite at any time. The range is
    // decided here instead, and the hit reports a distance that passes or fails those comparisons whatever they hold. The
    // game uses the distance for nothing else.
    private const float InRange = 0f;
    private const float OutOfRange = float.MaxValue;

    protected override MethodBase GetTargetMethod()
    {
        return typeof(GameWorld).GetMethod(nameof(GameWorld.FindInteractable));
    }

    [PatchPrefix]
    public static bool Prefix(Ray ray, out RaycastHit hit, ref GameObject __result)
    {
        var settings = EFTHardSettings.Instance;

        if (CameraInteractionRay.Is(ray))
        {
            __result = FindFromCamera(ray, settings.PLAYER_RAYCAST_DISTANCE, out hit);
            return false;
        }

        var maxDistance = Mathf.Max(settings.LOOT_RAYCAST_DISTANCE, settings.PLAYER_RAYCAST_DISTANCE + settings.BEHIND_CAST);
        var target = FindTarget(ray, maxDistance, null, out hit);
        __result = target != null && !IsObstructed(ray.origin, hit.m_Point, null) ? target : null;

        return false;
    }

    private static GameObject FindFromCamera(Ray ray, float playerDistance, out RaycastHit hit)
    {
        var range = Plugin.InteractionRange.Value;
        // The game has no distance check of its own for players, only the length of the cast, and checks the BTR, tripwires
        // and event objects by their distance from the body. So the cast reaches at least as far past the eye as the game's
        // own does, and a target beyond the range is still returned, only marked as out of range.
        var reach = Mathf.Max(range, playerDistance + CameraInteractionRay.EyeDistance);
        var ownRoot = LocalPlayer.Root;

        var target = FindTarget(ray, reach, ownRoot, out hit);
        if (target == null)
            return null;

        hit.m_Distance = hit.m_Distance <= range ? InRange : OutOfRange;

        return IsObstructed(ray.origin, hit.m_Point, ownRoot) ? null : target;
    }

    private static GameObject FindTarget(Ray ray, float maxDistance, Transform ownRoot, out RaycastHit hit)
    {
        var origin = ray.origin;
        var direction = ray.direction;
        var radius = Plugin.InteractionRayRadius.Value;
        var mask = GameWorld.InteractiveLootMaskWPlayer;
        var travelled = 0f;

        for (var i = 0; i <= MaxOwnColliders && travelled < maxDistance; i++)
        {
            var step = new Ray(origin + direction * travelled, direction);
            if (!PhysicsExtensions.SphereCast(step, radius, out hit, maxDistance - travelled, mask))
                return null;

            // Counted from the start of the ray, not of this step
            hit.m_Distance += travelled;

            var collider = hit.collider;
            if (collider == null)
                return null;
            if (ownRoot == null || !collider.transform.IsChildOf(ownRoot))
                return collider.gameObject;

            travelled = hit.m_Distance + OwnColliderStep;
        }

        hit = default;
        return null;
    }

    private static bool IsObstructed(Vector3 start, Vector3 end, Transform ownRoot)
    {
        var mask = GameWorld.LootMaskObstruction;

        if (ownRoot == null)
            return Physics.Linecast(start, end, mask);

        for (var i = 0; i <= MaxOwnColliders; i++)
        {
            if (!Physics.Linecast(start, end, out var hit, mask))
                return false;

            var blocker = hit.collider;
            if (blocker == null || !blocker.transform.IsChildOf(ownRoot))
                return true;

            // Not past the end, the line would turn around
            var toEnd = end - hit.m_Point;
            var left = toEnd.magnitude;
            if (left <= OwnColliderStep)
                return false;
            start = hit.m_Point + toEnd * (OwnColliderStep / left);
        }

        return true;
    }
}

[SuppressMessage("ReSharper", "InconsistentNaming")]
public class PlayerInteractionRayPrefixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(Player).GetProperty(nameof(Player.InteractionRay))?.GetGetMethod();
    }

    [PatchPrefix]
    public static bool Prefix(Player __instance, ref Ray __result)
    {
        if (!__instance.IsYourPlayer)
            return true;

        var body = __instance.PlayerBody;
        if (body == null || body.PointOfView?.Value != EPointOfView.ThirdPerson)
            return UseGameRay();

        var camera = CameraManager.Instance?.Camera;
        if (camera == null)
            return UseGameRay();

        var cameraTransform = camera.transform;
        var origin = cameraTransform.position;
        __result = new Ray(origin, cameraTransform.forward);
        CameraInteractionRay.Set(__instance, origin);

        return false;
    }

    private static bool UseGameRay()
    {
        CameraInteractionRay.Clear();
        return true;
    }
}