# Strafe — player guide

This server shows two extra panels on your HUD. When you joined, your game downloaded a small HUD addon
(26 KB) from the Steam Workshop. That is all it installs: no game files are changed, nothing runs on your
PC, and it does not affect VAC.

---

## Keystrokes (bottom-left)

```
        [W]
    [A] [S] [D]   [M1] [M2]
[SHIFT] [CTRL] [SPACE]
```

A key turns **green** while it is held. M1/M2 are your mouse buttons (shoot / alternate fire or scope).
Use it to check your counter-strafing: when you stop, the opposite key should flash briefly, then
nothing.

## Accuracy card (bottom-centre)

```
[ ACCURATE ]  34 / 82 u/s   100%   TAGGED -42%
[====|=======                         ]
●  ●  ◆  ●  ○  ○  ○  ○  ○  ○
LAST  ACCURATE   34 u/s (0.4×)   bullet #1   HIT · punch 0.8°
```

### The verdict

| Label | Colour | Meaning |
| --- | --- | --- |
| **ACCURATE** | green | A shot fired right now goes where your weapon is most accurate. |
| **MOVING** | red | You are faster than the weapon's accurate speed. Shots spread out. |
| **AIRBORNE** | purple | You are in the air. Shots are very inaccurate. |
| **RECOIL** | yellow | Only with `!recoil` on: the gun has not recovered from your last shots yet. |

### Speed

`34 / 82 u/s` means you are moving at 34 units/s and your weapon is accurate up to 82 u/s. The first
number is green while you are under the limit and red above it.

Every weapon is fully accurate at or below **34% of its maximum running speed**, so the limit changes
with your weapon (and with scoping or switching fire modes).

### The speed bar

Fills as you move. The **white mark** is your weapon's accuracy limit: green up to it, red past it.
Stop before the mark, then shoot.

### Quality %

How close a shot right now is to the best your weapon can do, standing or crouched. 100% = as accurate as
possible. Crouching raises the weapon's best accuracy, so crouch-standing still is also 100%.

### TAGGED

Appears when you have been hit and the game slows you down (`-42%` = you can only move at 58% speed for
a moment). Being tagged does not make you inaccurate by itself, but it changes how fast you can stop
and re-peek.

### Shot dots

Your last 10 shots, oldest on the left, newest on the right. The colour is the verdict when the shot was
fired. A **diamond** ◆ instead of a circle means that bullet hit a player.

### LAST line

Details of your most recent shot: verdict, your speed when you fired (and how many times the limit that
was), which bullet of the spray it was, and, if it hit, the aim punch you had at that moment.

---

## Commands

Type these in chat (or `css_…` in the console).

| Command | What it does |
| --- | --- |
| `!keys` | Show / hide the keystroke panel. |
| `!acc` | Show / hide the accuracy card. |
| `!recoil` | Count leftover recoil in the verdict (adds the yellow RECOIL state). Off by default. |
| `!hudpos keys <x> <y>` | Move the keystroke panel. Both 0–15; higher x = further right, higher y = higher up. |
| `!hudpos acc <y>` | Move the accuracy card up or down (0–15). |
| `!shots` | Print your recent shots with every number to the console (open it with `~`). |
| `!shotsclear` | Clear your shot dots. |

Your settings reset when you leave the server.

## Tips

* **Counter-strafe**: tap the opposite direction key to stop. Shoot once the bar is left of the white
  mark; the verdict turns green at the same moment.
* **Shift-walking** with most rifles keeps you just under the limit, so you stay accurate while moving
  slowly. Watch the bar to learn where that is for each gun.
* **Spray vs tap**: turn on `!recoil` to see how long each weapon needs between taps before the next
  bullet is back to full accuracy.

## Something wrong?

* **No HUD at all**: reconnect so the game can finish downloading the addon. If it still does not show,
  tell an admin.
* **Boxes but no text**: tell an admin; `!hudrebuild` fixes it.
* **Panel covers something**: move it with `!hudpos`.
