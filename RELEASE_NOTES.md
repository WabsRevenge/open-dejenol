# OpenDejenol release notes

Each version's section is shown in the game once, on the main menu, the first time it starts after
an update (`ReleaseNotes`, the title's "What's new" box), and is pasted as the notes of the GitHub
release. Write the section in the same commit as the version bump (docs/RELEASING.md). Plain
markdown only: `## x.y.z` headings, paragraphs, `-` lists one level deep, `**bold**`, `***bold italic***` and links,
which the box shows as plain text. The downloads paragraph belongs on the GitHub release only.

## 0.2.2

**Bugfixes**
- Chests properly play sounds upon opening or triggering a trap.
- Fixed a bug where buttons or hotkeys would not work if the Spell tab textbox was focused.
- Fixed a bug where switching party members and then clicking an item in the pack would not select it.
- Fixed a bug that made the Seer less likely to find a monster lair compared to the original game.

**Mod updates**
***Quality of Life 1.16.0***
- When the General Store is opened, shift-clicking an item in the pack identifies it, ctrl-click sells it. Only unequipped items can be sold in this way.
- Equipped items cannot be used to fulfill item quests.

***Engine changes (new mod)***
- Enables changes that alter the behavior of the engine, intentionally breaking game faithfulness. This can make the game easier or harder, use with discretion.
- First toggle: more accurate seer. Gives the seer a percent chance (decreasing with dungeon level) to find an exact copy of the searched monster. For item searches, the seer will generally be more accurate about providing the names of monsters with high chances to drop the item.
## 0.2.1

Controller support in the dungeon, a sharper dungeon view, and a macOS fix.

- **Controllers (new, dungeon only for now):** play the dungeon with a game controller (Xbox-style; others through Steam Input). Thanks to WabsRevenge.
  - D-pad or left stick: forward, turn left/right, turn around (held, it repeats)
  - A: open chest · B: stop fighting · X: fight · Y: spells
  - Left shoulder: pick up body · Right shoulder: take stairs, chute, etc.
  - Back: drop body · Start: automap · Back + Start: exit to main menu
  - Left stick click: defend · Right stick click: next party member

  Town, menus and the other windows still use the mouse and keyboard.
- **Dungeon view:**
  - The thin vertical lines between wall pieces are gone (#17). Thanks to sarcouth for the report and WabsRevenge for the fix.
  - The view is drawn with crisp pixels like the original, instead of being smoothed when the window is enlarged. Thanks to WabsRevenge.
- **macOS:** dragging anything (an item onto the store, a spell onto a buffer) no longer crashes the game. Thanks to GoFasterCloud.
