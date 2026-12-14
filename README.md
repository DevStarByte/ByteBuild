# ByteBuild

![Godot 4.8](https://img.shields.io/badge/Godot-4.8%20.NET-478CBF?style=flat-square&logo=godotengine&logoColor=white)
![C#](https://img.shields.io/badge/language-C%23-239120?style=flat-square)
![Platforms](https://img.shields.io/badge/platforms-Linux%20%7C%20Windows%20%7C%20macOS-1677FF?style=flat-square)
![License](https://img.shields.io/badge/license-PolyForm%20Strict%201.0.0-FF3B55?style=flat-square)

A 3D construction-company game: start with one crew in the empty town of Millbrook, bid on tenders against two rival builders, and watch the town grow building by building.

Built with C# and [Godot 4.8 .NET](https://godotengine.org).

## The game

- **Building sites.** Every building goes up in stages you can watch: the excavator digs the pit and trucks haul the dirt away, the foundation is poured, walls rise block by block behind scaffolding, the roof is tiled, and the interior is fitted out. Workers walk the site, carry materials and work each stage.
- **Building types.** Family houses, corner shops, apartment blocks, office buildings, museums, warehouses and town parks, each with its own shape, interior, grounds and schedule.
- **Tenders.** Clients put jobs out to tender. Bid low to win or high to earn more, and choose cheap, standard or premium materials; your reputation counts like a discount.
- **Your company.** Hire and fire workers with their own skills, wages and moods, found up to four site teams, use the bank's credit line, and handle events like rain, late deliveries and inspections.
- **Millbrook.** Five districts open as your company grows, from Linden Street to Harbor Heights, with a river, a harbour, traffic and people on the streets. A minimap shows who owns what.
- **Winning.** When the town is full, the builder whose buildings are worth the most wins, as long as you kept a good name and didn't go bankrupt.

## Install

Download the installer for your system from the [latest release](https://github.com/DevStarByte/ByteBuild/releases/latest). On Arch Linux: `sudo pacman -S bytebuild` from the [devstarbyte] repo.

## Build from source

You need Godot 4.8 .NET and the .NET 10 SDK.

```sh
dotnet build
godot-mono --path .                      # play
godot-mono --headless --path . -- --selftest   # the game's own checks
godot-mono --headless --path . -- --balance    # simulate many games per strategy
```

## Releases

Push a tag like `v1.0.0` and the Release workflow builds installers for Windows, macOS and Linux, publishes a GitHub release and updates the [devstarbyte] pacman repo. `v1.1.0-beta.1` tags become pre-releases (`bytebuild-beta` only).

## License

[PolyForm Strict 1.0.0](LICENSE.md). Third-party components: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
