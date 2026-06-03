# BlackMirror

A Puck (B897) plugin that spawns a bot on the opposing team and makes it **mirror a
target player's stick and body every physics tick** — a "play against your reflection"
opponent, in the spirit of [RLBot](https://rlbot.org/) mirror bots.

## Why it never desyncs

The bot doesn't run its own AI or physics. Every `FixedUpdate`, `MirrorBot` reads the
target player's *live* body + stick world pose, mirrors it, and writes it straight onto
the bot's (kinematic) rigidbodies via `MovePosition`/`MoveRotation`. Because the bot's
pose is re-derived from the source each frame — never integrated — it structurally
cannot drift out of sync. Blade angle and handedness are mirrored the same way.

Kinematic rigidbodies still sweep-collide, so the mirror physically blocks and strikes
the puck — it's a real opponent, not a ghost.

It also mirrors **head free-look**: when you hold look, the bot's head/torso snap to the
mirror of where you're looking (the bot has no camera, so this is driven directly onto its
mesh each frame), and it wears **your name, number, handedness and full cosmetic loadout**
(cloned from your `CustomizationState`) in its own team's colours.

**On by default:** as soon as you (the host) are on the ice it auto-spawns your mirror.
Turn it off (`/mirror off` or F1) and it stays off for the session.

## The mirror paradox (puck lock)

In a **true reflection** the bot imparts the equal-and-opposite Z (toward/away-from-net)
force, so the puck's net forward/back progress cancels and it can only travel left↔right
along the mirror line. BlackMirror enforces this: while plane mirroring is active it
zeroes each puck's mirror-normal (Z) velocity and eases it onto the mirror plane. The
puck can never cross toward either net. Toggle with `/mirror puck off`.

## Mirror modes

- **Plane** (default) — true reflection across centre ice (`z = 0`). Flips left/right
  (your right-hand move shows as the bot's left). Flips handedness + blade-angle sign.
  A rigid mesh can't be turned into its literal mirror image by rotation, so the body
  rotation is the closest proper rotation to the reflection; combined with the hand/blade
  flips it reads as a mirror.
- **Point** — 180° rotation about centre ice. A "shadow" opponent always directly across
  the centre dot. Chirality preserved; physically the cleanest. (Puck lock doesn't apply.)

## F1 panel

Press **F1** (host client) for a control panel: toggle the mirror, switch Plane/Point,
toggle puck lock, and mirror a player by name. Esc or F1 closes it. (IMGUI panel, toggled
via the new Input System — same key the Open World mod uses.)

## Chat commands (server/host)

| Command | Effect |
| --- | --- |
| `/mirror` | toggle on/off, mirroring whoever typed it |
| `/mirror on` / `/mirror off` | explicit |
| `/mirror <name>` | mirror that player (substring match) |
| `/mirror mode plane\|point` | switch mirror geometry |
| `/mirror puck on\|off` | lock the puck to the mirror line (plane mode) |
| `/mirror reload` | reload `config/blackmirror.json` |
| `/mirror status` | report current state |

## Requirements & notes

- **Host/server only.** Like all Puck bots, it's server-authoritative — run it where you
  host (listen server or dedicated). Clients see the bot via normal network replication.
- The bot is hidden from player lists, vote counts, "server full" accounting, join/leave
  chat, and puck-touch attribution (`BotHidePatches`), so it doesn't disrupt the game.
- Config: `<install>/config/blackmirror.json`. Output: `Plugins/BlackMirror/BlackMirror.dll`.

## Build

```
dotnet build BlackMirror.csproj -c Release
```

References every DLL in `…/Puck/Puck_Data/Managed` so it always builds against the live
game build, and copies the DLL into `…/Puck/Plugins/BlackMirror` automatically.
