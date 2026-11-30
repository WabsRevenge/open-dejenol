namespace Mordor.Core;

/// <summary>
/// Why a character was saved: the <c>cause</c> of its log's record (docs/design/SAVES-0.2.md 4.5;
/// docs/CHARACTER_LOG.md). Stable lower-case phrases the game editor groups and filters on, approved
/// by the owner on 2026-11-28, and the only ones a character save accepts
/// (<see cref="Character.Save(string, string, string?)"/> throws on any other, and on none): a save
/// made without saying why fails, in play and in the checks. A record's <c>detail</c> is free text
/// beside it - the item, the spell, who raised them - and what tells two saves of one cause apart
/// (a session's end is <see cref="ExitToMainMenu"/> with the detail "Exit Mordor").
/// </summary>
public static class SaveCause
{
    // the dungeon (DungeonWindow's SaveChar and the saves beside it)
    public const string FightWon = "fight won";
    public const string MonsterKilled = "monster killed";
    public const string ChestOpened = "chest opened";
    public const string ChestTeleport = "chest teleport";
    public const string ItemUsed = "item used";
    public const string SpellCast = "spell cast";
    public const string Stairs = "stairs";
    public const string Chute = "chute";
    public const string Teleported = "teleported";
    public const string Died = "died";
    public const string EnteredArea = "entered area";
    public const string AreaReloaded = "area reloaded";
    public const string Waited = "waited";
    public const string Command = "command";
    public const string Equipped = "equipped";
    public const string ItemsMoved = "items moved";
    public const string BodyPickedUp = "body picked up";
    public const string BodyDropped = "body dropped";
    public const string CompanionLetGo = "companion let go";
    public const string CompanionNamed = "companion named";
    public const string JoinedParty = "joined party";
    public const string Gave = "gave";
    public const string PartyChanged = "party changed";
    public const string PartyOptions = "party options";
    public const string ExitToMainMenu = "exit to main menu";
    public const string EnteredDungeon = "entered dungeon";

    // the city
    public const string ArrivalInTown = "arrival in town";
    public const string LevelUp = "level up";
    public const string Store = "store";
    public const string Morgue = "morgue";
    public const string Raised = "raised";
    public const string BodyDelivered = "body delivered";
    public const string Rescued = "rescued";
    public const string Exchange = "exchange";
    public const string Guild = "guild";
    public const string RaisedBy = "raised by";

    // a character's file made or rewritten whole
    public const string Created = "created";
    public const string ConvertedFrom01 = "converted from 0.1";
    public const string ImportedFromOriginal = "imported from the original";
    // stored as written since 0.2's first records; the tool, since renamed the Game Editor, shows it as
    // "edited in Game Editor" (HistoryWindow.CauseShown) and keeps writing this phrase, so every log agrees
    public const string EditedInSaveTool = "edited in Save Tool";
    public const string Compacted = Storage.Log.CharacterLog.CompactedCause;

    /// <summary>Every cause, in the order of the design's table.</summary>
    public static readonly IReadOnlyList<string> All = new[]
    {
        FightWon, MonsterKilled, ChestOpened, ChestTeleport, ItemUsed, SpellCast, Stairs, Chute, Teleported, Died,
        EnteredArea, AreaReloaded, Waited, Command, Equipped, ItemsMoved, BodyPickedUp, BodyDropped, CompanionLetGo,
        CompanionNamed, JoinedParty, Gave, PartyChanged, PartyOptions, ExitToMainMenu, EnteredDungeon,
        ArrivalInTown, LevelUp, Store, Morgue, Raised, BodyDelivered, Rescued, Exchange, Guild, RaisedBy,
        Created, ConvertedFrom01, ImportedFromOriginal, EditedInSaveTool, Compacted,
    };

    private static readonly HashSet<string> Known = new(All, StringComparer.Ordinal);

    /// <summary>Whether <paramref name="cause"/> is one of <see cref="All"/>, exactly.</summary>
    public static bool IsKnown(string? cause) => cause != null && Known.Contains(cause);

    /// <summary>Throws unless <paramref name="cause"/> is one of <see cref="All"/>: every character save says why.</summary>
    public static void Require(string? cause)
    {
        if (string.IsNullOrWhiteSpace(cause)) throw new ArgumentException("every character save says why (SaveCause)");
        if (!IsKnown(cause)) throw new ArgumentException($"\"{cause}\" is not a save cause (SaveCause.All)");
    }
}
