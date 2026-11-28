namespace Mordor.Core.Storage.Log;

/// <summary>
/// JSON Merge Patch, RFC 7386: what a character log record's <c>set</c> is
/// (docs/design/SAVES-0.2.md 4.3). Objects merge member by member and recursively, a member set to
/// null is removed, and anything else - arrays included - replaces the old value whole.
/// </summary>
public static class MergePatch
{
    /// <summary>
    /// RFC 7386 section 2, MergePatch(Target, Patch), exactly: a patch that is not an object is the
    /// result; an object patch turns a target that is not an object into {} first, removes each
    /// member it sets to null and merges each other member into the target's. The inputs are not
    /// changed; what the patch does not touch is shared with the target.
    /// </summary>
    public static JNode Apply(JNode target, JNode patch)
    {
        if (patch is not JObject p) return patch;
        var t = target as JObject ?? JObject.Empty;
        if (p.Count == 0) return t;
        var members = t.CopyMembers();
        foreach (var (name, value) in p.Members)
        {
            if (value is JNull) members.Remove(name);
            else members[name] = Apply(members.TryGetValue(name, out var old) ? old : JNode.Null, value);
        }
        return new JObject(members);
    }

    /// <summary>
    /// The smallest merge patch that takes <paramref name="before"/> to <paramref name="after"/>,
    /// both objects without null members (<see cref="JNode.WithoutNullMembers"/>), as 4.3 makes it:
    /// each member of the new that is absent from the old or differs - recursing where both are
    /// objects, so only the changed members of a nested object are written - and null for each
    /// member of the old absent from the new. Arrays and scalars that differ are written whole.
    /// The empty object when nothing changed.
    /// </summary>
    public static JObject Diff(JObject before, JObject after)
    {
        Dictionary<string, JNode>? patch = null;
        foreach (var (name, now) in after.Members)
        {
            if (now is JNull) throw new ArgumentException("Diff takes trees without null members");
            if (before.TryGet(name, out var was))
            {
                if (was.DeepEquals(now)) continue;
                JNode change = was is JObject wo && now is JObject no ? Diff(wo, no) : now;
                (patch ??= new(StringComparer.Ordinal))[name] = change;
            }
            else (patch ??= new(StringComparer.Ordinal))[name] = now;
        }
        foreach (var name in before.Members.Keys)
            if (!after.TryGet(name, out _)) (patch ??= new(StringComparer.Ordinal))[name] = JNode.Null;
        return patch == null ? JObject.Empty : new JObject(patch);
    }
}
