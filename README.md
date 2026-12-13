# Makera Z1 Jog for the MX Creative Console

Jog a **Makera Z1 / Z1 Pro** desktop CNC with the **Logitech MX Creative Console**. Choose the axis and
step size on the keypad and turn the dialpad's big dial like a handwheel. The plugin talks to the
machine over Wi-Fi with the stock firmware. Nothing is installed on the machine.

![Keypad pages: jog and setup](docs/images/keypad.png)

> [!WARNING]
> This is an independent community project, not affiliated with Makera or Logitech. It moves a real
> machine: keep a hand near the Z1's own stop button and use it at your own risk.

## Features

- **Jog wheel** on the dial. Each step moves the selected axis by the selected step (0.005–5 mm).
- **Live keys:** every axis key shows its work position, and the selected axis and step light up orange.
- **Machine keys:** set work zero, hold / resume, stop, unlock, Z up, home, go to XY zero.
- **Safe jogging:** jog moves are clamped to the machine's soft limits, a fast spin can't run away,
  and clicks the machine can't take right away are dropped, never stored.
- **Finds the Z1 by itself** on your network. An IP address can also be entered by hand.
- Works alongside Makera Studio: both can be connected at the same time.

## Requirements

- macOS with Logi Options+ (Logi Plugin Service 6.4 or newer)
- MX Creative Console (keypad and/or dialpad)
- Makera Z1 or Z1 Pro on stock firmware, on the same Wi-Fi as the Mac

## Install

1. Download `Z1Jog_x_y.lplug4` from [Releases](../../releases/latest) and double-click it.
2. If macOS asks whether Logi may find devices on your local network, allow it. You can also do this
   later under *System Settings › Privacy & Security › Local Network*.
3. In Options+, open the keypad or dialpad and drag actions from **Makera Z1 Jog** onto keys and dials.

## Actions

| Group | Action | What it does |
|---|---|---|
| – | **Jog wheel** (selected axis, or fixed X / Y / Z / A) | For the big dial: jogs one step per detent |
| – | **Step size (turn)** | For the roller: changes the step size |
| Select axis | Axis X / Y / Z / A | Selects the axis the jog wheel moves and shows its position |
| Step size | Step 0.005 … 5 mm, next, previous | Selects the step size |
| Set work zero | Zero X / Y / Z / XY / XYZ | Sets the work zero. **Press twice within 2 s** |
| Machine | Hold, Resume | Pauses motion and carries on: the job keeps its place |
| Machine | Stop | Halts at once, like Stop in Makera Studio. Unlock afterwards |
| Machine | Unlock | Clears an alarm (`$X`) |
| Machine | Z up | Moves Z just under its home position |
| Machine | Home | Homing cycle (`$H`). **Press twice** |
| Machine | Go to XY zero | Z up first, then X/Y to the work zero. **Press twice** |
| – | Z1 status | Shows the connection and machine state. Press to reconnect |
| – | Z1 settings | IP address, click sound, dial ticks per step, damping, direction. Press to apply |

The suggested layout is in the picture above.

> [!IMPORTANT]
> Don't restyle the plugin's keys in the Options+ icon editor. An edited icon becomes a still
> picture, so the key stops showing positions and selections. If it already happened, reset the icon
> to default in the icon editor.

## Settings

Put **Z1 settings** on a key, fill in its fields in Options+ and press the key once to apply them.

| Setting | Default | Meaning |
|---|---|---|
| Z1 IP address | empty | Empty: find the machine by its broadcast |
| Click sound, volume | off, 60 % | A click per step, a thud for dropped clicks, a double beep at a soft limit |
| Dial ticks per step | 1 | More ticks: turn further for each step |
| Damp acceleration | on | At most one step per dial event, however fast the dial spins |
| Reverse dial direction | off | |

## How jogging stays safe

- Jogs are short moves to absolute machine positions (`G53 G1 …`). The machine is never left in
  relative mode (G91), even if the Wi-Fi drops mid-turn.
- Every 40 ms the clicks become one move. What goes beyond a small lead is dropped, so when the dial
  stops the axis stops: within about 1–2 mm at 0.1 mm steps, and at most about 10 mm when spinning
  wildly at 1 mm steps. Jog speed is capped at 1500 mm/min (X/Y) and 600 mm/min (Z).
- The soft limits are read from the machine (`M211`). Moves stop at the limit instead of triggering
  an alarm.
- While a job runs, another move is under way, or the machine doesn't answer, clicks are dropped.
  They never run later.

## Troubleshooting

| Problem | Fix |
|---|---|
| Keys show old values or don't change | Reset the icon to default in the Options+ icon editor (see above) |
| Status stays on SEARCHING | Allow Local Network access for Logi, or enter the IP in Z1 settings |
| Nothing works after an update | Options+ settings › Restart Logi Plugin Service |

The plugin log is in `~/Library/Application Support/Logi/LogiPluginService/Logs/plugin_logs/`.

## Build from source

```sh
dotnet build src -c Release      # .NET 10 SDK; on a Mac this also links the build into Logi Plugin Service
dotnet tool install --global LogiPluginTool
logiplugintool pack bin/Release Z1Jog.lplug4
```

Architecture, protocol notes, tests against the machine simulator and the key-art system are covered
in [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md).

## Credits

- The machine protocol and the jog engine are ported from
  [makera-z1-pendant](https://github.com/jimmyvegas29/makera-z1-pendant) by jimmyvegas29 (MIT).
  Its simulator also runs this plugin's tests.
- Built with the [Logi Actions SDK](https://logitech.github.io/actions-sdk-docs/).
- Made by David, built with Claude.

Makera and Z1 are trademarks of Makera; Logitech, Logi and MX are trademarks of Logitech. They are
used here only to describe compatibility.

## License

[MIT](LICENSE)
