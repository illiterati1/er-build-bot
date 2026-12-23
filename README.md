# ER Build Bot

A Twitch and YouTube chat bot for Elden Ring streamers. When someone in chat types `!build`, the bot reads your
character straight from the running game and posts your build:

```
RL 124 | Vig 60 Mnd 20 End 30 Str 18 Dex 50 Int 9 Fai 9 Arc 7 | R: Keen Uchigatana +25 [Unsheathe], Rivers of Blood +10 | L: Rotten Crystal Sword +10 | Armor: White Mask, Raptor's Black Feathers, Bloodhound Knight Gauntlets, Bloodhound Knight Greaves | Talismans: Shard of Alexander, Rotten Winged Sword Insignia, Millicent's Prosthesis, Lord of Blood's Exultation | Tears: Crimsonspill Crystal Tear, Opaline Hardtear
```

Long builds are split into several messages, numbered `(1/2)`, `(2/2)`. YouTube messages are shorter
(200 characters, Twitch allows 500), so a build takes about 3 messages there. The bot reads the game at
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

## Twitch Setup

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

## YouTube setup

YouTube needs a Google app of your own (free, about 10 minutes, once):

1. Create a project at [console.cloud.google.com](https://console.cloud.google.com).
2. Enable **YouTube Data API v3** for it.
3. Under Google Auth Platform, in Branding/Audience, choose **External**. Add yourself as a test user,
   then click **Publish app**. If you leave it in Testing mode, Google makes you sign in again every 7 days.
4. Under Clients, choose Create client, with type **TVs and Limited Input devices**. Copy the client ID and
   secret into `config.ini` as `youtube_client_id` and `youtube_client_secret`.
5. Set `platforms = youtube` (or `platforms = twitch, youtube` for both).
6. Run the bot and sign in with the code it shows. Google warns that the app isn't verified: click
   **Advanced**, then **Go to ...**. It's your own app, so that's fine.

The bot remembers the login in `youtube_token.json`. If one platform's sign-in fails, the other still
runs.

**Quota.** Google gives each project 10,000 units a day, and reading chat uses some on every check. The
bot reads chat only while a character is loaded in Elden Ring, so game-closed time costs nothing. At the
default 15 seconds, reading chat takes about 8 hours of game time a day. A lower `youtube_poll_seconds`
gives faster replies but fewer hours. Each `!build` answer on YouTube costs about 60 units (3 messages
of 20 each); `youtube_cooldown` (default 120 seconds) limits how often that can happen. While the bot is
open but you're not live, it uses about 60 units an hour checking whether you've gone live. You can ask Google for more quota in Google Cloud. If the quota runs out, the bot
says so in its window and tries again every 15 minutes. Console lines start with
[Twitch] or [YouTube].

The bot only joins a chat while a broadcast is live. If you end the stream and start another, it attaches
to the new one by itself. Messages typed before it attached, or while the game was closed, aren't answered.

## Settings (`config.ini`)

| Setting | Default | What it does |
|---|---|---|
| `channel` | (empty) | Your Twitch channel name. Empty = the channel of the account the bot signs in as. Set it if the bot posts from a separate bot account. |
| `command` | `!build` | The chat command. |
| `cooldown` | `30` | Seconds before the command works again. Repeats during this time are ignored. |
| `mods_only` | `false` | `true` = only moderators and you can use the command. |
| `show` | `level, stats, weapons, armor, talismans, tears` | What the bot shows, in this order. |
| `separator` | <code>&#124;</code> | What goes between sections: any character or text, such as `•` or `//`. The bot adds a space on each side. |
| `mark_active` | `false` | `true` = marks the weapon in each hand that's currently held, with a `*`. |
| `client_id` | (built in) | Only if you registered your own Twitch application. |
| `platforms` | `twitch` | Where the bot answers: `twitch`, `youtube` or `twitch, youtube`. |
| `youtube_client_id` | (empty) | Your Google OAuth client ID. See YouTube setup. |
| `youtube_client_secret` | (empty) | Your Google OAuth client secret. See YouTube setup. |
| `youtube_cooldown` | `120` | Seconds before the command works again on YouTube (`cooldown` applies to Twitch). Each YouTube answer uses about 60 quota units, so keep this high. |
| `youtube_poll_seconds` | `15` | Seconds between checks of YouTube chat (minimum 5). Lower = faster replies, but uses up your daily YouTube quota sooner. |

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
- **"Waiting for you to go live on YouTube":** the bot only attaches to YouTube chat while a broadcast is
  live. It keeps checking and attaches once you are.
- **Nothing happens on `!build`:** check the bot's window. It prints a line for every command it
  answers, and why it reconnected if the connection dropped.

## Privacy

`token.json` and `youtube_token.json` (and their `.tmp` copies, which can be left behind) are passwords
for the accounts the bot posts as, and so is `youtube_client_secret` in `config.ini`. Don't share them or
show them on stream.
To revoke the bot's access, go to Twitch → Settings → Connections and disconnect it, or for YouTube, to
[myaccount.google.com/connections](https://myaccount.google.com/connections) and remove the app.

## Building from source

The bot is C# 5 and builds with the compiler that comes with Windows, with no other tools needed.

- From WSL: `./build.sh` builds `bin/er-build-bot.exe`, `./build.sh test` runs the tests, and
  `./build.sh release` builds the release zip.
- `data/names.json` (item names) is generated by `scripts/build_names.py` from the game's unpacked
  files, and is built into the exe.

## License

MIT, see [LICENSE](LICENSE).
