using System.Collections.Generic;
using UnityEngine;

namespace HollywoodCam.Collision;

/// <summary>
///     The collider of a raycast hit without a new wrapper object per hit: RaycastHit.collider makes one every time nothing
///     else holds it, so the ones already seen are held here. Only the wrappers are kept, nothing derived from them, so
///     whatever the caller checks on the collider is read fresh.
/// </summary>
public class HitColliders
{
    // The surroundings of one place are far below this; past it everything is dropped rather than tracking what is stale
    private const int Capacity = 256;

    // By the hit's raw collider id, which is a plain field read
    private readonly Dictionary<ulong, Collider> _held = new(Capacity);

    public Collider Get(in RaycastHit hit)
    {
        var id = hit.m_Collider.m_rawData;

        // Unity null: a destroyed collider's id is not trusted
        if (_held.TryGetValue(id, out var collider) && collider != null)
            return collider;

        collider = hit.collider;
        if (collider == null)
            return collider;

        if (_held.Count >= Capacity)
            _held.Clear();

        _held[id] = collider;
        return collider;
    }
}
