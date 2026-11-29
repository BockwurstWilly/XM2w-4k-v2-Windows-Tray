# Glossary – what the settings do

A short explanation of every setting in XM2w 4k v2 Companion. If you are unsure, keep the default: the mouse works
well out of the box.

## Basic

**CPI (counts per inch)**
How far the cursor moves per inch of mouse movement. Higher CPI = faster cursor. Often also called DPI.
The XM2w supports 10–30000. Most players use 400–1600 together with a matching in-game sensitivity.

**CPI levels / active level**
The mouse stores up to 4 CPI values. The CPI button on the bottom cycles through them; the *active level* is
the one used right now.

**X/Y separately**
Different CPI for horizontal (X) and vertical (Y) movement. Rarely needed; leave X and Y equal if unsure.

**Lift-off distance (LOD)**
How high you can lift the mouse before the sensor stops tracking. Low values (0.7–1.0 mm) stop the cursor from
jumping when you lift and reposition the mouse; higher values help on uneven or soft pads.

**Angle snapping**
Straightens slightly wobbly movements into perfectly horizontal or vertical lines. Nice for drawing straight
lines, but it changes your real hand movement, so most gamers keep it **off**.

**Ripple control**
Smooths sensor noise ("jitter") at very high CPI. Adds a little delay; usually **off** unless you use very high CPI.

**Turn LED off on lift-off**
The sensor LED switches off while the mouse is lifted. Saves a little power.

## Advanced

**Polling rate**
How often per second the mouse reports its position to the PC. 1000 Hz = every 1 ms, 4000 Hz = every 0.25 ms.
Higher = smoother and slightly lower latency, but more battery use and more CPU load.
- *4000 / 2000 / 1000 Hz (no power saving)*: full performance.
- *1000 Hz (power saving)*: the mouse saves power when idle; good for desktop work.
- *125 Hz (office mode)*: lowest consumption, noticeably less smooth.
On the cable the mouse always uses 1000 Hz. The **Polling rate test** in the tray menu shows the real rate.

**Motion sync**
Aligns sensor readings with the moments the PC polls the mouse, for more consistent movement. Costs a tiny bit
of latency. A matter of taste.

**Slamclick filter**
Ignores the false clicks that can happen when you put the mouse down hard (common when lifting and "slamming" it
in fast games).

**Glass mode**
Tunes the sensor for glass mouse pads. Only two lift-off distances are available then (1.0 and 2.0 mm).

**Force maximum sensor FPS**
Keeps the sensor at its highest frame rate instead of lowering it when moving slowly. Slightly more consistent
tracking, more battery use.

**Sensor angle**
Rotates the sensor's coordinate system. Use it if your cursor drifts up or down when you move the mouse
"straight" sideways because of the way you hold it. 0 = no correction.

**Multiclick filter**
Prevents one press from being counted as two clicks (double-click problem of worn switches). Unlocked, you can
set it per button (0–25, default 8). Higher = stricter filtering. It is **not** a debounce delay: lower values
do not make clicks faster.

**SPDT (GX Speed / GX Safe)**
The left and right switches can work in SPDT mode, which detects the press and release electrically and needs
no click filter.
- *GX Speed*: fastest response.
- *GX Safe*: slightly more conservative, protects against accidental double clicks.
- *Off*: classic mode with the multiclick filter.

## Buttons

Right, middle, forward and back buttons and the wheel can be assigned to another mouse button, scrolling, the
CPI cycle, media keys (play/pause, next/previous track, volume, mute), opening the browser or explorer, or be
disabled. The left button and the CPI button are fixed.

## Power

**Power saving after … minutes**
After this idle time the mouse lowers its activity to save battery. It wakes instantly when moved.

**Deep sleep after … minutes**
After this idle time the mouse goes to deep sleep. Waking up takes a moment (move it or click). While asleep the
tray shows "?" because the mouse does not answer.

## App features

**Profiles**
A saved set of all mouse settings. Switch between them from the tray menu, e.g. "Gaming" (4000 Hz) and
"Office" (1000 Hz power saving).

**Automatic profiles**
Switches the profile when a certain program comes to the foreground, e.g. `cs2.exe → Gaming`, and an optional
default profile for everything else.

**CPI display**
Shows the new CPI value on screen when you press the CPI button.

**Battery history / remaining runtime**
The tray app logs every battery reading. From the drain since the last charge it estimates how long the battery
will last (real time, including idle and sleep).

**Backups**
Before every change the previous settings are saved to `%LOCALAPPDATA%\XM2wBattery\Backups`. *Restore …* in the
settings window writes one back.

**Factory reset**
Restores the mouse's original settings. Your current settings are backed up first.
