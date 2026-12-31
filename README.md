<p align="center"><img src="docs/workshop/titel.png" alt="Verboten – Base Claims &amp; Anti-Griefing"></p>

# Build an autolathe. Your base is protected.

Base claims and anti-griefing for multiplayer. Only the host or dedicated server needs it, players join with a plain game.

Strangers can stare at your base all day. Touching it is verboten. And no, a hacked client won't get them far either.

![Hausordnung · house rules](docs/workshop/hausordnung.png)

1. Your autolathe claims everything you and your friends built around it, plus 5 m, from bedrock to sky. The claim grows and shrinks with your base, up to 50 x 50 m. If that's not enough, put another autolathe at the edge. You get 3 claims and they can touch.

   ![Border flares around a base](docs/workshop/fackeln.gif)

2. You can build a base together first and put the autolathe up last. It covers what all of you built, and everyone with at least 5 parts in it can keep doing everything there. If most of it was built by someone else, they get asked first.
3. Friends can do everything you can, on your bases and theirs. Only adding or removing people stays with the owner. If one of you ends the friendship, it ends for both.
4. Guests can open the doors at all your bases. That's it.
5. Strangers can walk in and look around as long as they like, but doors stay shut for them. Flares at the border and a line in the chat tell them whose base it is. If someone gets locked in, they leave the server, join again and stand outside.
6. Inside your claim strangers can't build, tear down, open crates, use machines, dig, touch your animals or shoot. They can't drag you out of bed or take your suit while you're asleep either. Junk they throw over the fence lands back at their feet and you get told who tried what.

   ![A grenade thrown over the fence lands back](docs/workshop/granate.gif)

7. Fire and gas are off limits too. Strangers and guests can't light flares, weld, arm grenades, use extinguishers or open tanks in your base, and their jetpacks let no gas out. Anything else they bring gets switched off, except suit, helmet, lights, tablet and tools.
8. Explosions don't hurt your claim, no matter who blew what up. Only your own machines going boom inside your base can still wreck it.
9. Griefing from outside doesn't work either. Strangers can't hook a microwave pylon into your grid, land a rocket on your launch mount or drop a delivery into your base.
10. Strangers have to keep their claims 10 m away from yours, and nobody gets to claim the landing zone.
11. If you and your friends don't show up for 7 days of server time, your base turns derelict and anyone can take it over. Come back before someone grabs it and it stays yours.

![Befehle · commands](docs/workshop/befehle.png)

```text
/claim help            your base, a map, the rules
/claim check           can I build here? shows the borders too
/claim guest <name>    may open your doors
/claim friend <name>   may do everything, both ways
                       no name needed if they're standing next to you
/claim yes             accept a friendship
/claim remove <name>   ends it again
/claim pin <code>      IP servers: keeps your bases yours
```

Part of the name is enough and typos are fine.

![The help window with the map](docs/workshop/hilfe.png)

![Für Gastgeber · for hosts](docs/workshop/gastgeber.png)

1. Install BepInEx 5 and [StationeersLaunchPad](https://github.com/StationeersLaunchPad/StationeersLaunchPad) on the machine that runs the world.
2. Subscribe on the [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3860511422), start the world, done.
3. Dedicated server: grab the [latest release](https://github.com/R3adux/Verboten/releases/latest) and unpack it into the server's mods folder. Stationeers Server UI (SSUI) works too.

Settings in `BepInEx/config/verboten.stationeers.cfg`:

| Setting | Default | |
|---|---|---|
| Language | English | English or Deutsch |
| ClaimsPerPlayer | 3 | claims per player |
| ClaimExpiryDays | 7 | server days until an unattended base turns derelict |
| BuildingInLandingZone | true | false: only admins build at the landing zone |
| AdminSteamIds | empty | more admins, the host always is one. Over IP they need a PIN first |

Admins can rename, delete, hand over and list all bases and reset PINs. On dedicated servers everyone joins over IP, so do it in this order: join, set a PIN with `/claim pin`, then put your SteamID into AdminSteamIds and restart. Pick a long one, it's all that keeps others from being you. `/claim owner server` gives a base to the server. Anyone can visit it and open doors, only admins can change it, and it never turns derelict. If someone just gets on everybody's nerves, use kick or ban in the server console. That works over IP too.

![Gut zu wissen · good to know](docs/workshop/gut-zu-wissen.png)

- Claims are always rectangles. A big or weirdly shaped base just gets a few, each with its own autolathe.
- Friendships are always between two players, so a group of four needs six. Annoying, I know.
- Old worlds work too. Every base with an autolathe is protected from the first start, nobody has to rebuild anything.
- Nobody can claim a base you built without asking you, even if you don't have an autolathe yet. The 7 days count there too.
- Storms aren't covered. The weather can't read signs.
- You can remove the mod any time. Claims live in their own file, your save stays as it is.

---

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/workshop/slogan.png">
  <img src="docs/workshop/slogan-hell.png" alt="Vertrauen ist gut, Verboten ist besser · Trust is good, Verboten is better">
</picture>

Bugs go in the [Workshop comments](https://steamcommunity.com/sharedfiles/filedetails/comments/3860511422), ideally with `BepInEx/LogOutput.log`.

*Deutsch: Mit Language = Deutsch in der Konfigurationsdatei sind alle Texte im Spiel auf Deutsch.*

<sub>Build: `dotnet build -c Release` with the game's managed DLLs (see `Verboten.csproj`), tests: `dotnet test tests/Verboten.Tests`. MIT licence.</sub>
