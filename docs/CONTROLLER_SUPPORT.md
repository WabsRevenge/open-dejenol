# Controller support

The first controller milestone covers dungeon gameplay. It uses SDL3's standardized gamepad mapping and emits logical `GameAction` values; controller input does not synthesize keyboard events. Keyboard movement and the dungeon's movement/command buttons use the same action handler for the actions supported here.

## Default dungeon bindings

| Controller input | Action |
| --- | --- |
| D-pad or left stick up | Move forward |
| D-pad or left stick left/right | Turn left/right |
| D-pad or left stick down | Turn around |
| South / A | Open chest |
| East / B | Stop combat |
| West / X | Fight |
| North / Y | Open Spells |
| Back / View | Drop body |
| Start / Menu | Open automap |
| Back + Start | Exit to main menu (confirmation required) |
| Left shoulder | Pick up body |
| Right shoulder | Take stairs, chute, etc. |
| Left stick click | Defend |
| Right stick click | Select next party member |

Directional input repeats after a short initial delay and uses a stick dead zone. The gamepad is polled only while dungeon play is active and the game window has focus. SDL-mapped Xbox controllers work through the standard gamepad interface. A Steam Controller needs Steam Input to expose a supported gamepad mapping if SDL does not recognize its native layout.

## Follow-up scope

The action model and SDL input source are kept separate so the next phase can add town actions and UI navigation, user-editable bindings, prompt glyphs, and broader device support without routing controller input through keyboard shortcuts. The rest of the game's keyboard command set remains available in this first milestone.
