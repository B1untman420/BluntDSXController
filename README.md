<p align="center">
  <img src="docs/images/banner.png" alt="Blunt DSX — use any controller in any game" width="100%">
</p>

<p align="center">
  <img alt="Windows 10 and 11" src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?style=for-the-badge&logo=windows&logoColor=white">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512BD4?style=for-the-badge&logo=dotnet&logoColor=white">
  <img alt="WPF" src="https://img.shields.io/badge/UI-WPF-2DD4BF?style=for-the-badge">
  <img alt="Early preview" src="https://img.shields.io/badge/status-early%20preview-F59E0B?style=for-the-badge">
</p>

<h3 align="center">Plug in whatever controller you own. Play whatever game you want.</h3>

<p align="center">
  Blunt DSX reads <b>any</b> controller and turns it into the one your game expects:<br>
  an Xbox 360 pad, a DualShock 4, or plain keyboard and mouse for games with no controller support at all.
</p>

---

## 🎮 What it does

| | |
|---|---|
| **Any controller in** | Xbox, DualSense, DualShock 4, Switch Pro, 8BitDo, generic USB pads. If Windows can see it, Blunt DSX can read it. That includes adapters such as the **Cronus Zen**, which shows up on a PC as a controller. |
| **The right controller out** | Games see a real Xbox 360 or DualShock 4 controller, so they just work. No per-game patches. |
| **No controller support? No problem** | Bind buttons to keys, a stick to WASD and the other stick to the mouse. Old PC games, emulators and desktop apps become couch-friendly. |
| **Profiles that switch themselves** | Make one setup per game and Blunt DSX swaps to it when that game comes to the front. |
| **See what you are pressing** | A live view of every stick, trigger and button, and mapping rows that light up as you press. |
| **DualSense extras** | Lightbar colour and adaptive trigger presets, plus rumble passed through from the game. |

<p align="center">
  <img src="docs/images/output.png" alt="The Output tab: choose what games see" width="90%">
</p>

## ✨ Features

- **Emulate an Xbox 360 or DualShock 4 controller.** Each connected controller gets its own emulated one, so local multiplayer works.
- **Keyboard and mouse output.** Every button, trigger and stick direction can press a key, a mouse button or the scroll wheel. Either stick can move the pointer or scroll.
- **Both at once.** Run an emulated controller *and* key bindings together, for example to put a keyboard-only action on a back paddle.
- **Full button remapping.** Send any physical button to any button on the emulated controller, or to nothing. Swap the sticks with one tick.
- **Stick and trigger tuning.** Per-stick deadzones, inverted axes, and an adjustable press point for sticks and triggers used as buttons.
- **Mouse feel you can dial in.** Pointer speed, a precision curve for fine aiming, and scroll speed.
- **Rumble passthrough.** Vibration from the game reaches your real controller.
- **Automatic profile switching** by the name of the program in front.
- **One-click driver setup.** The app downloads and installs the controller driver it needs, and verifies the download is properly signed before running it.
- **Settings save themselves.** No save button; every change is applied live and written to disk.
- **Safe by design.** Held keys are released the moment you stop, and keyboard output pauses while the Blunt DSX window is in front so a controller button can never click its own settings.

## 📸 Screenshots

| Button layout | Keyboard & mouse |
|:---:|:---:|
| <img src="docs/images/button-layout.png" alt="Button layout tab"> | <img src="docs/images/keyboard-mouse.png" alt="Keyboard and mouse tab"> |
| Remap any control. Rows light up while you hold the button. | WASD on one stick, the mouse on the other, keys on everything else. |

| Sticks & triggers | Lights & adaptive triggers |
|:---:|:---:|
| <img src="docs/images/sticks.png" alt="Sticks and triggers tab"> | <img src="docs/images/lights-triggers.png" alt="Lights and adaptive triggers tab"> |
| Deadzones, inversion and press points. | Lightbar colour and DualSense trigger effects. |

## 🔧 How it works

```mermaid
flowchart LR
    A["🎮 Your controller<br/>Xbox · DualSense · Switch Pro · generic"] --> B["Blunt DSX<br/>deadzones · remapping · profiles"]
    B --> C["Emulated Xbox 360 controller"]
    B --> D["Emulated DualShock 4 controller"]
    B --> E["Keyboard and mouse input"]
    C --> G["🕹️ Your game"]
    D --> G
    E --> G
    G -. rumble .-> B
    B -. rumble · lightbar · triggers .-> A
```

Controllers are read through [SDL3](https://www.libsdl.org/), which knows the layout of hundreds of devices. Emulated controllers are created by the [ViGEmBus](https://github.com/nefarius/ViGEmBus) driver, so games see them as real hardware. Keyboard and mouse input is sent at scan-code level, which is what most games listen for.

## 🚀 Getting started

### You need

| | |
|---|---|
| **Windows 10 or 11** (64-bit) | |
| **[Visual Studio 2026](https://visualstudio.microsoft.com/)** | With the **.NET desktop development** workload, which includes everything needed to build the app. The free Community edition is fine. |
| **[ViGEmBus driver](https://github.com/nefarius/ViGEmBus/releases/latest)** | Only for emulated Xbox / DualShock controllers. **You do not need to fetch it yourself:** on first start the app offers to download and install it for you. Keyboard and mouse output works without it. |

### Build it in Visual Studio

1. **Get the source.** Click the green **Code** button at the top of this page and choose **Download ZIP**, then unzip it. Or clone it from inside Visual Studio with **Clone a repository** and this address:
   ```
   https://github.com/B1untman420/BluntDSXController.git
   ```
2. **Open `BluntDSX.sln`** in Visual Studio.
3. **Set the build type to `Release`** in the toolbar drop-down.
4. **Press `F5`** to build and start it, or use **Build → Build Solution** to build only.

Visual Studio downloads the two libraries the project uses by itself the first time you build. The finished program is `bin\Release\net10.0-windows\win-x64\BluntDSX.exe`.

The window opens with three starter profiles ready to go.

### First steps

1. **Connect your controller.** It appears in the left panel with a live view of its sticks and buttons.
2. **Pick a profile**, or make your own:
   - *Xbox 360 controller* — the safe choice for almost every game.
   - *DualShock 4 controller* — for games with PlayStation button prompts.
   - *Keyboard + mouse* — for games with no controller support.
3. **Press Start emulation.** The status pill turns green and your game sees the new controller.

## 🗂️ Profiles

A profile is one complete setup: what games see, the button layout, the key bindings, stick tuning and lighting. Use **New**, **Copy** and **Delete** in the profile card to manage them.

To switch automatically, open the **Output** tab and list program names under *Switch to it automatically for*, exactly as Task Manager shows them:

```
eldenring, GTA5
```

Settings live in `%AppData%\BluntDSX\settings.json`.

## 💡 Tips and troubleshooting

<details>
<summary><b>The game reacts twice to every button press</b></summary>

The game is seeing both your real controller and the emulated one. Hide the real one from games with [HidHide](https://github.com/nefarius/HidHide), and allow Blunt DSX to keep seeing it.
</details>

<details>
<summary><b>"Controller driver missing" in the bottom-left corner</b></summary>

Click <b>Download and install driver</b> in that box. Blunt DSX downloads the official, signed installer from the <a href="https://github.com/nefarius/ViGEmBus/releases/latest">ViGEmBus release page</a>, checks its signature and starts it; Windows asks for permission once. The box turns green by itself a few seconds after the installer finishes, with no restart of the app.
</details>

<details>
<summary><b>Key bindings do nothing in one particular game</b></summary>

If the game runs as administrator, Windows blocks input from normal programs. Run Blunt DSX as administrator too.
</details>

<details>
<summary><b>My controller is not listed</b></summary>

Check that it shows up in Windows under <i>Set up USB game controllers</i>. To see exactly what Blunt DSX detects, run:

```powershell
BluntDSX.exe --probe devices.txt
```
</details>

<details>
<summary><b>The camera drifts by itself</b></summary>

Raise that stick's deadzone on the <b>Sticks & triggers</b> tab.
</details>

## 🚧 Project status

This is an early preview. Known gaps:

- Adaptive trigger presets are a first pass and may need tuning on real DualSense hardware.
- HidHide is not built in yet; hiding the physical controller is a manual step.
- Gyro and touchpad input are not mapped yet.
- There is no installer or pre-built download yet; build it in Visual Studio as shown above.

Bug reports and ideas are welcome in [Issues](../../issues).

## 🧱 Project layout

| File | What is in it |
|---|---|
| [`BluntDSX.sln`](BluntDSX.sln) | The Visual Studio solution. Open this one. |
| [`Engine.cs`](Engine.cs) | The input loop: finds controllers, reads them, applies deadzones and remapping, drives the outputs. |
| [`Outputs.cs`](Outputs.cs) | The emulated controllers and the keyboard/mouse sender. |
| [`Profile.cs`](Profile.cs) | Profiles, default bindings and saving to disk. |
| [`PadState.cs`](PadState.cs) | The shared model of a controller's buttons, sticks and triggers. |
| [`Sdl.cs`](Sdl.cs) | The SDL3 bindings the app uses. |
| [`DriverInstaller.cs`](DriverInstaller.cs) | Downloads, verifies and starts the ViGEmBus installer. |
| [`MainWindow.xaml`](MainWindow.xaml) / [`.cs`](MainWindow.xaml.cs) | The user interface. |

## 🙏 Built with

- [SDL3](https://www.libsdl.org/) for controller input, via the native library shipped with [ppy/SDL3-CS](https://github.com/ppy/SDL3-CS)
- [ViGEmBus](https://github.com/nefarius/ViGEmBus) and [ViGEm.NET](https://github.com/nefarius/ViGEm.NET) for emulated controllers
- [.NET](https://dotnet.microsoft.com/) and WPF

---

<p align="center">
  <img src="docs/images/logo.png" alt="Blunt DSX logo" width="72"><br>
  <sub>Blunt DSX is an independent project. It is not affiliated with or endorsed by Sony, Microsoft, Nintendo or any other controller software.<br>
  Xbox, DualShock, DualSense and Switch are trademarks of their respective owners.</sub>
</p>
