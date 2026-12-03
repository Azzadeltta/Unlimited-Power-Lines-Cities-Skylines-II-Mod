# Unlimited Power Lines

<img src="Properties/Thumbnail.png" alt="Unlimited Power Lines icon" width="256">

A Cities: Skylines II mod that raises high-voltage power lines from 400 MW to 100,000 MW, so a single line can carry everything a city produces.

**[Get it on Paradox Mods](https://mods.paradoxplaza.com/mods/170389/Windows)**

Questions, feedback and problem reports go in the [discussion thread on the Paradox forum](https://forum.paradoxplaza.com/forum/threads/unlimited-power-lines-mod-discussion.1952951/).

## Why

High-voltage lines are capped at 400 MW each. A growing city ends up with bundles of parallel lines whose only job is moving power from one side of the map to the other. Water and sewage pipes never had that problem, because the game gives them a capacity so large it is never reached. This mod does the same for transmission lines.

## What it does

|  | Vanilla | With the mod |
|---|---|---|
| High-voltage line | 400 MW | 100,000 MW |
| High-voltage ground cable | 400 MW | 100,000 MW |
| Low-voltage cables and roads | unchanged | unchanged |

- **Works on existing cities.** Lines you have already built get the new capacity when the save loads.
- **Fixes the electricity overlay for these lines.** The game animates a line by how full it is, which makes a 100,000 MW line look idle and can even draw a busy line flowing backwards. With the mod, the animation on a high-voltage line shows its share of the city's power production: a line carrying everything you generate runs at full speed, one carrying half runs at half.
- **No settings and no UI.** It is either installed or not.
- **Reversible.** Remove the mod and the original limits come back the next time the city loads.

## Screenshots

![Power line tooltip showing a capacity of 100,000 MW](Properties/Screenshots/01-power-line-capacity.png)

![Power plants feeding shared high-voltage lines, in the electricity view](Properties/Screenshots/02-power-plant-grid.png)

![Eight power plants connected to one line corridor, seen from above](Properties/Screenshots/03-plants-overview.png)

![Transmission towers carrying power away from the plants](Properties/Screenshots/04-transmission-towers.png)

## Compatibility

- Built and tested on game version 1.7.0f1.
- Safe to add to or remove from an existing save.
- May conflict with other mods that change power line capacity or redraw the electricity overlay.

## How it works

The mod has two small systems.

**Capacity** (`UnlimitedPowerLinesSystem`). Every kind of power line is defined by a prefab that carries a capacity number, and the game keeps two copies of it: the managed prefab object and the ECS component the simulation reads. Just before each load, the mod writes the new value into both. During loading the game then does the rest itself: it re-copies the managed value onto the component, and it refreshes the capacity of every existing line from the prefab. Patching only the component would work on the first load of a session and silently revert on the second.

**Overlay** (`PowerLineFlowOverlaySystem`). The game fills 16 flow samples along every utility lane as `127 * flow / capacity`, using 32-bit arithmetic that overflows above roughly 1,690 MW on one line. This system runs right after the game's overlay job and recomputes those samples for high-voltage lanes with 64-bit arithmetic, dividing by the city's total power production instead of the line's capacity. If the city produces nothing itself, it scales to the busiest line. It writes display data only and switches itself off if it ever fails.

The two decisions the mod makes are isolated in two short files, so they are easy to change:

- `CapacityPolicy.cs`: which connections are raised, and to what.
- `FlowDisplayPolicy.cs`: what counts as full speed in the overlay.

## Building from source

You need the game installed and the .NET SDK (the project was built with .NET SDK 10). The official modding toolchain is not required: the project compiles directly against the assemblies in the game's `Cities2_Data\Managed` folder, so it is always built for the game version you have installed.

```
dotnet build -c Release -p:GamePath="C:\path\to\Cities Skylines II"
```

If the game is in the default Steam location, `-p:GamePath` can be left out. To avoid typing it every time, put the path in a `LocalPaths.props` file next to the project file; the comment at the top of `UnlimitedPowerLines.csproj` shows the format, and the file is ignored by git.

The mod's files end up in `dist\UnlimitedPowerLines`.

To try a build in the game, add `-p:DeployLocal=true`. This also copies it into the game's local `Mods` folder. If you are subscribed to the published mod, turn it off in your playset first, because the game does not load two copies of the same mod.

## Changelog

**1.0.1**
- Updated for game version 1.7.0. No gameplay changes.

**1.0.0**
- High-voltage power lines and ground cables carry 100,000 MW instead of 400 MW
- Works on existing cities: lines already built are updated when the save loads
- Electricity overlay: flow on a high-voltage line is drawn as its share of the city's power production, so busy lines no longer look idle or run backwards
- Low-voltage cables and roads are unchanged

## Credits

The code and the icon were created with an AI assistant (Claude), directed and tested in game by the author.

## License

MIT. See [LICENSE](LICENSE).
