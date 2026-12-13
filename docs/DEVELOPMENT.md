# Development notes

## Layout

```
src/
  Core/        machine link, protocol, jog engine, discovery, click sound, controller (no Logitech types)
  Actions/     the plugin's keys and dials (Logi Actions SDK)
  Helpers/     key art (KeyArt, KeyImage, Icons), logging, resources
  package/     metadata, plugin icon, icon template (DefaultIconTemplate.ict)
tests/         checks for Core, against the machine simulator when it runs
tools/render/  renders every key in every state to PNG and composes the previews in docs/images
```

`src/Core` compiles without the Logi Plugin API, which is what makes it testable on its own.

## Machine protocol

Ported from [makera-z1-pendant](https://github.com/jimmyvegas29/makera-z1-pendant), whose
`docs/DEVELOPMENT.md` has the details and the measurements taken on a real Z1.

- TCP port 2222 on the machine's Wi-Fi board. Frames: `86 68 | len | type | payload | CRC-16/XMODEM | 55 AA`.
  `0xA2` carries one command line, `0xA1` one real-time byte (`?` status, `!` hold, `~` resume, `0x18` halt).
- The machine broadcasts `name,ip,port,busy,state` on UDP 3333. The plugin only listens while it has no
  machine, so the port is free for Makera Studio the rest of the time.
- Several clients can be connected at once (Makera Studio and this plugin).
- Status is polled every 200 ms, or every 50 ms while jogging. If no status reply arrives for 1.5 s and
  a line may still be in flight, the socket is reset (linger 0) so that the line can't run late.

## Jog engine (`Core/JogEngine.cs`)

- Every 40 ms the dial clicks collected become one `G53 G1` move to an absolute machine position.
- The feed is the hand speed, corrected so that about 0.12 s of motion stays queued.
- The lead plus waiting clicks is capped near braking distance plus a floor of 15 clicks (at most
  5 mm). Anything above the cap is dropped.
- A session starts only from a status that arrived after the first click, while the machine is standing
  still. If the machine leaves the commanded path, the session ends.
- Soft limits come from `M211`. Moves are clamped and never reversed by the clamp.

`Z1Controller.DialTicks` sits in front of the engine. It implements the virtual detents (ticks per step)
and the damping: Options+ sends 2–10 ticks per dial event, and damping turns each event into one step.

## Threading

- Key presses and dial events return at once.
- State changes only set a flag. One timer thread (100 ms) redraws the keys, calling every handler on
  its own so one failure can't block the rest, and saves settings 0.5 s after the last change.
- Each action redraws only when its own "signature" (what the key shows) changes.

## Key art

Keys are drawn by `KeyArt` (one method per key type) on a shared grid. See `docs/images/sheet_all_states.png`.

- **Grid:** the primary glyph or icon is centred at 44 % of the key height, and icons are 40 % of the key
  size. There is one bottom line with its baseline at 79 % and a cap height of 10 % (never below 6 px).
- **Safe area:** 12 % inset on every side. The two top corners are rounded with a 13 % radius on top of
  that, because the keypad's top-left and top-right keys have large outer radii. Text that doesn't fit is
  shrunk, and the smallest keys use shorter words.
- **Type:** Cera Compact Pro, which ships with the Logi Plugin Service, with a fallback to Brown. Positions
  use fixed-width digits.
- **Colours:**

  | Colour | Hex | Use |
  |---|---|---|
  | Graphite | `#1B1D21` | Key face |
  | Orange | `#FF7A00` | Selected |
  | Green | `#2EC86E` | Ready / go |
  | Blue | `#1E7FF2` | Running |
  | Yellow | `#FFC81E` | Hold / press again |
  | Red | `#E5303A` | Stop / alarm |
  | Grey | `#4A4E55` | Offline |

- Icons are original line icons on a 24-unit grid, drawn from SVG at the exact pixel size and cached.
- `package/metadata/DefaultIconTemplate.ict` makes the image fill the whole key and hides the label
  Options+ would draw underneath.
- An icon a user edits in the Options+ icon editor overrides the template and becomes a still picture.

Render the previews (Linux or macOS, .NET 10, Python 3 with Pillow):

```sh
cd tools/render
dotnet build -c Release
dotnet bin/Release/net10.0/Render.dll out/keys
python3 compose.py out/keys          # writes docs/images
```

## Tests

```sh
git clone https://github.com/jimmyvegas29/makera-z1-pendant ../makera-z1-pendant
python3 ../makera-z1-pendant/python/z1sim.py --port 2223 --no-broadcast &
dotnet run --project tests -c Release -- 2223
```

Without a simulator only the offline checks run: protocol, status parsing, soft limits, and the
redraw and save plumbing. With the simulator the tests also check:

- slow and brisk turns with no clicks lost
- fast spins are capped
- clamping at the soft limits
- virtual detents and damping
- zero, hold, halt and unlock, home, and go to zero
- recovery from a Wi-Fi stall with no late moves

CI (`.github/workflows/build.yml`) runs the same steps on every push and attaches the `.lplug4` to
releases for tags `v*`.

## Packaging

```sh
dotnet build src -c Release -p:Z1NoLink=true
dotnet tool install --global LogiPluginTool
logiplugintool pack bin/Release Z1Jog_1_6.lplug4
logiplugintool verify Z1Jog_1_6.lplug4
```

The version lives in `src/package/metadata/LoupedeckPackage.yaml` (and `<Version>` in the csproj).
On a Mac, a normal `dotnet build` also writes the development link into the Logi Plugin Service and
reloads the plugin.
