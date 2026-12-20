# ER Build Bot

A Twitch chat bot for Elden Ring streamers. When someone in chat types `!build`, the bot reads your
character straight from the running game and posts your build:

```
RL 124 | Vig 60 Mnd 20 End 30 Str 18 Dex 50 Int 9 Fai 9 Arc 7 | R: Keen Uchigatana +25 [Unsheathe], Rivers of Blood +10 | L: Rotten Crystal Sword +10 | Armor: White Mask, Raptor's Black Feathers, Bloodhound Knight Gauntlets, Bloodhound Knight Greaves | Talismans: Shard of Alexander, Rotten Winged Sword Insignia, Millicent's Prosthesis, Lord of Blood's Exultation | Tears: Crimsonspill Crystal Tear, Opaline Hardtear
```

Long builds are split into several messages, numbered `(1/2)`, `(2/2)`. The bot reads the game at
the moment someone asks, so a weapon you swapped in a second ago shows up.

It only **reads** the game's memory. It never changes anything in the game.

## Requirements

- Windows 10 or 11 (the .NET Framework 4.5+ it needs comes with Windows).
- **Easy Anti-Cheat must be off.** EAC blocks other programs from reading the game, and reading
  the game with EAC on could get you banned. Ways to play with EAC off:
  - Launch through a mod launcher such as [me3](https://github.com/garyttierney/me3), or Seamless Co-op.
  - Or start `eldenring.exe` directly from the game folder (offline only). You usually also need a
    text file named `steam_appid.txt` containing `1245620` next to `eldenring.exe`; without it Steam
    relaunches the game with EAC on.

  With EAC off you can't play online in the normal way (no regular summons or invasions).

## Setup

1. Download the latest zip from Releases and unzip it into its own folder.
2. Run `er-build-bot.exe`. On the first run it creates `config.ini` with the default settings,
   shows a code and opens [twitch.tv/activate](https://www.twitch.tv/activate). Log in with the
   account the bot should post as, enter the code and click Authorize.
   - Posting as your own account: nothing else to set up. The bot joins your channel.
   - Posting as a separate bot account: set `channel =` in `config.ini` to your channel, and make the
     bot a moderator there (`/mod botname`) so Twitch lets it post several messages quickly.
3. Leave the window open while you stream. Type `!build` in your chat to try it.

The bot remembers its login in `token.json` and renews it by itself. If it hasn't been used for 30
days, it asks you to authorize again. If that happens while you're streaming, the code appears only
in the bot's window (no browser opens, so nothing shows on stream). The window won't freeze if you
click inside it.

## Settings (`config.ini`)

| Setting | Default | What it does |
|---|---|---|
| `channel` | (empty) | Your Twitch channel name. Empty = the channel of the account the bot signs in as. Set it if the bot posts from a separate bot account. |
| `command` | `!build` | The chat command. |
| `cooldown` | `30` | Seconds before the command works again. Repeats during this time are ignored. |
| `mods_only` | `false` | `true` = only moderators and you can use the command. |
| `show` | `level, stats, weapons, armor, talismans, tears` | What the bot shows, in this order. |
| `mark_active` | `false` | `true` = marks the weapon in each hand that's currently held, with a `*`. |
| `client_id` | (built in) | Only if you registered your own Twitch application. |

Sections you can put in `show`:

| Section | Shows |
|---|---|
| `name` | Your character's name |
| `level` | Rune level |
| `stats` | The 8 base stats, as on the level-up screen |
| `weapons` | All equipped weapons, right hand then left, with Ashes of War |
| `armor` | Head, chest, arms, legs |
| `talismans` | Equipped talismans |
| `tears` | The two Physick tears |
| `ammo` | Equipped arrows and bolts |
| `spells` | Memorized spells |
| `great_rune` | Equipped Great Rune, and whether it's active |

## What chat sees when the build can't be read

| Reply | Why |
|---|---|
| Elden Ring isn't running right now. | The game is closed. |
| No character loaded right now. | Title screen, or loading. |
| This game version isn't supported yet — check for a bot update. | A game patch moved things in memory. Update the bot. |

## Troubleshooting

- **Windows protected your PC (SmartScreen):** the exe isn't signed. Click *More info → Run anyway*.
- **Antivirus warning:** reading another program's memory is something cheats also do, so some
  antivirus programs flag it. The bot is open source; you can read the code or build it yourself.
- **"This game version isn't supported yet":** a game update changed the memory layout. Check this
  page for a new release.
- **See what `!build` would post, without Twitch:** run `er-build-bot.exe --dump` from a command
  prompt (add `--all` for every section). It reads the game once and prints the result.
- **Nothing happens on `!build`:** check the bot's window. It prints a line for every command it
  answers, and why it reconnected if the connection dropped.

## Privacy

`token.json` (and `token.json.tmp`, a temporary copy that can be left behind) is a password for the
account the bot posts as. Don't share them or show them on stream.
To revoke the bot's access, go to Twitch → Settings → Connections and disconnect it.

## Building from source

The bot is C# 5 and builds with the compiler that comes with Windows, with no other tools needed.

- From WSL: `./build.sh` builds `bin/er-build-bot.exe`, `./build.sh test` runs the tests, and
  `./build.sh release` builds the release zip.
- `data/names.json` (item names) is generated by `scripts/build_names.py` from the game's unpacked
  files, and is built into the exe.

## License

MIT, see [LICENSE](LICENSE).
