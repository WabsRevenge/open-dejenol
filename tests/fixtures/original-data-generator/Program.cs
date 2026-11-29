// OriginalFixtureGen <out.zip>: writes the original-Mordor fixture (tests/fixtures/README.md).
// The FixtureGame is written into a new scratch folder (never over a game), its tables loaded, the
// DATA folder built in memory by OriginalDataFixture and zipped to <out.zip>, which must not exist.
using Mordor.Core;
using Mordor.Core.Import;
using Mordor.Fixtures;

if (args.Length != 1) { Console.Error.WriteLine("usage: OriginalFixtureGen <out.zip>"); return 2; }
if (File.Exists(args[0])) { Console.Error.WriteLine($"{args[0]} is there already; it is not written over"); return 2; }
string game = Path.Combine(Path.GetTempPath(), "OriginalFixtureGen-" + Guid.NewGuid().ToString("N")[..8]);
try
{
    FixtureGame.Write(game);
    Mdata1.LoadFrom(game); RaceData.LoadFrom(game); GuildData.LoadFrom(game);
    var items = MdrLoader.LoadItems(Path.Combine(game, "MDATA3.MDR"));
    var monsters = MdrLoader.LoadMonsters(Path.Combine(game, "MDATA5.MDR"));
    var levels = MdrLoader.LoadDungeon(Path.Combine(game, "MDATA11.MDR")).Select(f => f.HeaderAreaCount).ToList();
    short itemStamp = VbFile.Open(Path.Combine(game, "MDATA3.MDR"), 125)!.Integer(2);
    short monsterStamp = VbFile.Open(Path.Combine(game, "MDATA5.MDR"), 160)!.Integer(2);
    var files = OriginalDataFixture.Build(items, monsters, itemStamp, monsterStamp, levels);
    File.WriteAllBytes(args[0], OriginalDataFixture.Zip(files));
    foreach (var (name, bytes) in files) Console.WriteLine($"{name,-12} {bytes.Length,8}");
    return 0;
}
finally
{
    if (Directory.Exists(game)) Directory.Delete(game, true);
}
