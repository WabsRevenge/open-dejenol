namespace Mordor.Core.Storage.Tool;

/// <summary>A 0.1 character as the conversion to 0.2 would meet it (docs/design/SAVES-0.2.md 7.4).</summary>
public sealed class V01CharacterPlan
{
    /// <summary>Its 0.1 file (<c>Bob.json</c>): the key a <c>--rename</c> gives it by, as its id is drawn only in the conversion.</summary>
    public string FileName { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>The name the converted copy gets: <see cref="Name"/>, or the one given for it.</summary>
    public string NewName { get; set; } = "";
    public ToolCharacterStatus Status { get; set; }
    public List<string> Reasons { get; } = new();
}

/// <summary>
/// What converting a 0.1 source to 0.2 would meet, before anything is written: each character OK,
/// needing a rename (a name that breaks the rules, or two the same ignoring case - both), kept as its
/// 0.1 file (its file shared with a world or mod file), or unreadable (not converted, 7.4); with the new names
/// given (<c>--rename</c>, the GUI's prompts) held to the same rules and to each other. The CLI
/// stops with exit code 3 while anything still needs a rename (10.3); the converter (step 7) does
/// the rest.
/// </summary>
public sealed class V01Preflight
{
    public List<V01CharacterPlan> Characters { get; } = new();
    /// <summary>Keys given a new name that match no character.</summary>
    public List<string> UnknownKeys { get; } = new();

    public IEnumerable<V01CharacterPlan> NeedingRename => Characters.Where(c => c.Status == ToolCharacterStatus.NameClash);

    /// <summary>
    /// The plan for <paramref name="world"/>. <paramref name="renames"/> gives new names by 0.1 file
    /// name, or by the id <see cref="SaveWorld.AssignIds"/> gave the character.
    /// </summary>
    public static V01Preflight Build(SaveWorld world, IReadOnlyDictionary<string, string>? renames)
    {
        renames ??= new Dictionary<string, string>();
        var p = new V01Preflight();
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in world.Characters)
        {
            var plan = new V01CharacterPlan { FileName = c.FileName, Name = c.Name, NewName = c.Name };
            if (c.Status != CharacterStatus.Ok)
            {
                plan.Status = ToolCharacterStatus.Corrupt;
                plan.Reasons.Add("does not read as a character, so it is not converted: " + c.Reason);
                p.Characters.Add(plan);
                continue;
            }
            string? given = renames.TryGetValue(c.FileName, out var byFile) ? byFile
                          : c.Id != null && renames.TryGetValue(c.Id, out var byId) ? byId : null;
            if (given != null)
            {
                used.Add(c.FileName);
                if (c.Id != null) used.Add(c.Id);
                var (clean, problem) = NameRules.Clean(given);
                if (problem != NameProblem.None) { plan.Status = ToolCharacterStatus.NameClash; plan.Reasons.Add($"the new name \"{given}\": " + NameRules.Box(problem).Text); }
                else plan.NewName = clean;
            }
            else
            {
                var (clean, problem) = NameRules.Clean(c.Name);
                if (problem != NameProblem.None) { plan.Status = ToolCharacterStatus.NameClash; plan.Reasons.Add(NameRules.Box(problem).Text); }
                else if (!string.Equals(clean, c.Name, StringComparison.Ordinal)) plan.NewName = clean;   // NFC and trimmed, as the converter stores it
            }
            p.Characters.Add(plan);
        }
        foreach (var g in p.Characters.Where(c => c.Status != ToolCharacterStatus.Corrupt && c.Reasons.Count == 0)
                     .GroupBy(c => NameRules.Key(c.NewName), StringComparer.Ordinal).Where(g => g.Count() > 1))
            foreach (var c in g)
            {
                c.Status = ToolCharacterStatus.NameClash;
                c.Reasons.Add("the same name as " + string.Join(", ", g.Where(o => o != c).Select(o => $"{o.NewName} ({o.FileName})")) + ", ignoring case");
            }
        // a character in a world or a mod file: kept as its 0.1 file, not converted (7.4)
        foreach (var n in world.Notes.Where(n => n.Kind is SaveNoteKind.CharacterInModFile or SaveNoteKind.CharacterInWorldFile))
            if (p.Characters.FirstOrDefault(c => c.FileName == n.Subject) is V01CharacterPlan c)
            {
                c.Reasons.Add("kept as its 0.1 file in characters/, for the game editor's Upgrade: " + n.Text);
                if (c.Status == ToolCharacterStatus.Ok) c.Status = ToolCharacterStatus.V01;
            }
        foreach (string key in renames.Keys.Where(k => !used.Contains(k))) p.UnknownKeys.Add(key);
        return p;
    }
}
