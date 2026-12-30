# Elenchus

**A read-only diagnostic monitor for FlexRadio SmartSDR radios, for Windows.**

[![Downloads](https://img.shields.io/github/downloads/va3mw/Elenchus/total?label=downloads)](../../releases)

Elenchus (say it **eh-LENG-kus**) is the Socratic method of cross-examination: keep questioning until the fault shows
itself. Leave it running next to SmartSDR and it records what the radio reported before,
during and after a problem.

> This is an early, independent amateur radio project. It is not an official FlexRadio
> product and is not supported by FlexRadio. So far it has been tried on an AU-520.

![The Elenchus main window with the Mic peak tile and a red mic overdrive alarm in the log](docs/screenshot.png)

**User guide:** [va3mw.github.io/Elenchus](https://va3mw.github.io/Elenchus/)

## What it does

- **Live readings:** TX state, SWR, forward power, PA and FPGA temperature, supply voltages
  and fan RPM, plus a meter list with minimum and maximum values
- **Mic peak tile:** the last tile in the top row shows the microphone peak (dBFS) and flashes red for two seconds when it goes over 0 dBFS (clipping). Each overdrive is also logged as a red alarm entry that saves the 30 seconds either side, flagged on the Mic peak graph, and the transmit summary shows the max mic peak with MIC OVERDRIVE
- **Graphs:** a pop-out window, with a red line at each fault labelled with its log number, has two colour tabs: power and mic (forward and reflected power, mic level, mic peak),
  then fan speed with FPGA and PA temperature, over the last 5, 15 or 60 minutes, with transmit periods shaded
- **Tuner status:** ATU state is logged at connect and on every change
- **Internet flags:** `wan_connected` from the discovery broadcast beside the radio's own SmartLink
  status, with a verdict box that turns red when they are wrong or disagree. `wan_connected` shows
  `not heard` when the radio is on another network. Changes are logged
- **PGXL and TGXL:** when the radio reports a Power Genius XL or Tuner Genius XL, a second row of
  tiles shows the PGXL power, SWR, drive, drain current and temperature, and the TGXL power and SWR.
  Their peaks are added to the transmit log entries
- **Fault log:** radio messages, interlock faults, high SWR and PA status changes, each numbered
- **Transmit health:** every transmission is logged with its antenna, source, duration, peak power,
  maximum SWR, temperatures and fan speed, and minimum PA volts (not shown on Aurora, where it is not a valid reading)
- **Catches the unknown:** codes and interlock reasons it has never seen are flagged and kept
- **Flight recorder:** saves the data from 30 seconds before to 30 seconds after an event
- **Your notes:** add comments, and attach them to entries ("I pressed TUNE here")
- **Easy sharing:** copy entries to the clipboard, or send the log files

A transmission appears in the log like this (example values):

```
Transmit started, source TUNE, antenna ANT1
Transmit ended, source TUNE, 4.2 s: peak power 25.1 W, max SWR 1.32, max PA temp 41.0 C, max FPGA temp 55.0 C, max fan 1450 RPM, min PA volts 13.42 V, ATU TUNE_SUCCESSFUL
```

## Versions

The version is in the window title and in each log. [CHANGELOG.md](CHANGELOG.md) lists what
changed. Please quote the version when you report a problem.

## It leaves your radio alone, except for the Power test

Elenchus only identifies itself, subscribes to status and meters, and pings to keep an eye on
the connection. It never keys the transmitter or changes a setting.

## Buttons

| Where | Button | What it does |
| --- | --- | --- |
| Top bar | Power test | **Transmits.** Tests each band into a dummy load and writes a support report |
| Top bar | Past tests | Reads back saved power test reports |
| Top bar | Open log folder | Shows the log files |
| Top bar | Check for update | Installs the latest release, after asking |
| Top bar | Fix firewall | Adds the Windows Firewall rule, after asking |
| Top bar | Report new codes | Shows unknown codes and your own additions, to send as a GitHub issue |
| Help menu | User guide (or F1) | Opens a short guide |
| Help menu | Temperature units | Celsius or Fahrenheit on screen and in new transmit summaries |
| Help menu | Power alarm limits | Sets the percentages for the power alarms |
| Help menu | Clean up logs | Zips or deletes old session logs, after asking |
| Help menu | Install on this computer | Installs for your account, with shortcuts, after asking |
| Help menu | Remove from this computer | Uninstalls it, after asking |
| Help menu | About | Version and author |
| Main window | Find radios | Searches your network for radios |
| Main window | Mark | Adds a marker to the log and saves the data around it |
| Main window | Graphs | Opens the graphs (power and mic; fan and temperatures) |

## Getting it

**Download:** get `Elenchus-<version>-win-x64.zip` from the
[latest release](../../releases/latest), unzip it and run `Elenchus.exe`. Keep
`dictionary.json` in the same folder.

**Installing (optional):** open **Help**, then **Install on this computer**. Elenchus is
copied to `%LOCALAPPDATA%\Programs\Elenchus`, with a shortcut on the desktop and a
**VA3MW Tools** folder in the Start menu. No administrator rights are needed. The firewall
rule belongs to the program's location, so press **Fix firewall** once in the installed copy
if readings show `n/a`. Remove it from the Help menu, the Start menu or Windows' list of
installed apps. Your logs, settings and `dictionary.user.json` are kept.

**Or build it yourself:** install the .NET 10 SDK, then double-click `build.cmd`, or run
`.\build.ps1` in PowerShell. The program is written to the `publish` folder.

It runs on 64-bit Windows, and the built program does not need .NET installed. It is not code
signed, so Windows SmartScreen may warn you the first time.

**Updating:** from version 0.12.0, press **Check for update**. If there is a newer release,
Elenchus asks first, then downloads it, checks it against the checksum GitHub publishes,
installs it in the same folder and restarts. Your settings, logs, firewall rule and
`dictionary.user.json` stay.

## Using it

1. Start `Elenchus.exe`.
2. Type your radio's IP address and press Enter, or pick a radio from the list.
   Your last address is remembered.
3. If Windows Firewall asks, allow it on private networks. If the readings show `n/a`, press
   **Fix firewall**. See [Firewall rule](#firewall-rule).
4. Operate as usual. Press **Mark** when something looks wrong.

**Find radios** listens for the radio's broadcast and also tries TCP port 4992 across your
PC's subnet and your last radio's subnet (private addresses only). To search another subnet,
type it as `192.168.1.x` and press **Find radios**.

**Notes:** type in the box under the event list and press Enter. Select one or more entries
first to attach the note to them.

**Copying:** select entries (Shift or Ctrl click), then press Ctrl+C or right-click.
Untick **Auto-scroll events** to hold your place while reading.

## Power test

**This transmits.** Use a dummy load rated for the radio's full power: **500 W** for Aurora
radios (serial number third group starts with `05`), otherwise **100 W**. SmartSDR or Maestro
must be running with a transmit slice.

1. Connect, then press **Power test**.
2. Enter the support ticket number, choose the antenna port with the dummy load, enter the
   load's rating and confirm each statement.
3. For each band press **Test this band** and confirm, or **Skip band**. Elenchus changes
   band, bypasses the tuner, and sends 10 seconds at TUNE setting 10, then 10 seconds at 100
   if the first passed. On Aurora, TUNE settings are a percentage: 10 is about 50 W and 100
   about 500 W.
4. Press **Report**, then copy it into your ticket.

Every test is saved as it goes, named by date, time and serial number, in
`Documents\Elenchus\logs\power-tests`. Press **Past tests** to read or copy one later. Log
clean-up does not remove them.

**Reading the power figures:** a radio may not show exactly 100 watts on every band. This is due
to non-linearities in the power amplifier, and it is not a radio defect. RF power levels are
within 10% of the rated value either way (90 to 110 watts on a 100 W radio). They also depend
on the supply voltage.

The **whole test ends** if SWR rises by 0.3 or more above its usual value on that band, which
suggests the dummy load is failing. A band stops on a radio fault, SWR of 2.0 or more, lost meter data, or if the antenna, frequency
or power changes. **STOP** or Esc stops it, and a 20 second transmit time-out is set in the
radio as a backstop. Elenchus does not key unless the radio reports the band, antenna and
power that were asked for. **Practice run** does everything except transmit. Afterwards,
check your transmit antenna and turn the antenna tuner back on.

Bands are 160 m to 6 m without 60 m, at North American band centres (6 m at 50.313 MHz). On
100 W radios, DC voltage under load below 13.0 V is flagged (you can change the figure).

## Power alarms

Elenchus takes the first three transmit cycles made with the same settings as normal. If two
cycles in a row then show either of these, it logs a red **alarm** entry, saves the data
around it and marks the power graph:

| Alarm | Default | Judged in |
| --- | --- | --- |
| Forward power down | 15% | CW, digital modes, FM and TUNE |
| Reflected power up, as a share of forward | 15% | all modes |

Set your own percentages with **Help**, then **Power alarm limits**. Smaller is more
sensitive, and 0 turns an alarm off. A new limit applies from the next transmit cycle.

It starts a new baseline, without alarming, when you change power (RF or tune), the power
limit, antenna, mode, frequency (10 kHz steps), the tuner state, or the transmit audio level.
Baselines last while the connection does. A fault already present in the first three cycles
looks normal, so the SWR alarm still applies.

## Firewall rule

**You may have to add a Windows Firewall rule for Elenchus to work fully.** The meter readings
arrive as UDP packets from the radio. If they are blocked, Elenchus still connects and logs
radio messages, but the readings show `n/a` and the status line says there is no meter data.

**The easy way:** press **Fix firewall** in Elenchus and approve the Windows permission
prompt. It replaces any incoming rules for your copy of `Elenchus.exe` with one that allows
incoming UDP on private and domain networks.

To do it by hand instead:

1. Open **Windows Security**, then **Firewall & network protection**, then
   **Allow an app through firewall**.
2. Click **Change settings** and tick **Private** for Elenchus. If it is not listed, use
   **Allow another app** and browse to `Elenchus.exe`.
3. Restart Elenchus.

Or run this once in PowerShell **as Administrator**, using the real path to your copy:

```powershell
New-NetFirewallRule -DisplayName "Elenchus" -Direction Inbound -Program "C:\Tools\Elenchus\Elenchus.exe" -Protocol UDP -Action Allow -Profile Private
```

Windows rules apply to one file location, so a copy in a new folder needs its own rule. A
**Block** rule for Elenchus (left behind if the first prompt was dismissed) overrides an allow
rule, so delete it. This assumes your network is set to **Private** in Windows.

## Log files

Each connection gets its own folder under `Documents\Elenchus\logs`:

- `events.log`: numbered faults, warnings, markers and notes
- `capture-NNN.log`: API lines and meter samples around an event
- `traffic.log`: every API line sent and received
- `meters.csv`: last, minimum and maximum per meter, each second
- `meter-definitions.csv`: what the radio says each meter is

**Keeping them under control:** Elenchus offers to tidy up when the logs pass 500 MB (asking
at most weekly), or once a month when some are more than 30 days old. **Zip them** moves old
sessions to `logs\archive\<year-month>`. **Delete them** removes them for good and leaves the
archives alone. **Help**, then **Clean up logs**, does the same at any time.

> **Before you post a log publicly,** check it. Logs can contain your IP addresses, radio
> serial number, callsign and location.

## Teaching it new codes

`dictionary.json`, next to the program, holds the known message codes, interlock states and
reasons, and the SWR alarm level (`swrAlarm`, default 2.5). It is replaced by updates, so put
your own entries in `dictionary.user.json` beside it. Elenchus creates that file the first
time it runs, and updates never replace it. Reconnect to use a new entry.

**Sending new codes back:** when the radio sends something Elenchus does not know, or you add
an entry of your own, the **Report new codes** button shows a count. It shows you the text
first, with addresses, serial numbers, callsign and names removed where it recognises them.
You can edit it. It becomes a public GitHub issue only when you submit it, and you need a
GitHub account. Elenchus sends nothing by itself.

## PA fault status bits

The radio reports PA faults as bits of one status value (a uint8). Several can be set at once.
Elenchus logs them by name:

| Bit | Value | Fault |
|-----|-------|-------|
| 0 | 0x01 | Overcurrent |
| 1 | 0x02 | Load resistance |
| 2 | 0x04 | SWR |
| 3 | 0x08 | Temperature |
| 4 | 0x10 | Modulator |
| 5 | 0x20 | Return loss |
| 6 | 0x40 | Load R |
| 7 | 0x80 | QSK timeout |

A bit outside these is logged as not yet known, and can be sent with **Report new codes**.

### Overcurrent (0x01)

Background on this fault:

- The Overcurrent fault is the last line of defense for the PA, and the oldest fault of all.
- It is a **hardware fault**: no software is involved in detecting it or acting on it. It is the
  only hardware fault that cannot be inhibited.
- It detects the current the PA draws and shuts things down if it goes over a hardware limit.
  The limit was 10.6 A in alpha and very early production radios, and was raised to 12.5 A early
  in the production run to reduce false trips.
- It can be caused by antenna load problems, and also by hardware faults inside the radio.
- It acts in microseconds. Software faults are checked every millisecond, so a hardware fault can
  occur **with no software fault to give more information**. If more than one fault occurs, all of
  them are reported, so a bad antenna load could produce return loss or SWR, load resistance and
  Overcurrent faults from one event. If Overcurrent is the only one, there is nothing else to show.
- SWR foldback starts reducing power at 1.7:1 but does not cause a fault until 2.5:1, which is
  the limit for both the hardware and software SWR faults.

## PGXL and TGXL readings

Elenchus reads them from the meters the radio relays, so it needs no connection to the amplifier
or tuner. The PGXL sends forward power, return loss (shown as SWR), drive, drain current and PA
temperature. The TGXL sends forward power and return loss. Power at the meter's lowest level is
shown as 0 W. The PGXL's own extra readings (such as supply voltages and the second heatsink)
are only available on a direct connection to it, which Elenchus does not make.

**Reference:** how the radio relays these meters was learned from the
[AetherSDR](https://github.com/aethersdr/AetherSDR) project (GPL v3), in particular its
[PGXL telemetry source notes](https://github.com/aethersdr/AetherSDR/blob/main/docs/pgxl-telemetry-source-evidence.md)
and its meter handling. Elenchus's code is written separately and uses none of theirs. Thank you
to the AetherSDR authors.

## Known limits

- Only the low eight PA fault status (`PASTAT`) bits have known meanings. Any other bit shows as unknown.
- Normal ranges for voltage, temperature and fan speed are not judged.
- Meters differ between radio models, and some tiles may show `n/a`.
- The Mic peak tile, the mic overdrive alarm and the mic graphs use the radio's MIC and MICPEAK meters (dBFS). The tile and the overdrive alarm have been seen working on a real radio; the mic graph pages have not been checked on hardware yet.
- The PGXL and TGXL tiles have been checked with simulated meters only, not yet on real hardware.
- SmartLink is not supported. Use your LAN or a VPN.

## Author

Michael Walker, VA3MW (and Claude).

## For developers

- `src/Elenchus.Core`: protocol, meters, event detection and logging
- `src/Elenchus`: the Windows Forms screen
- `tools`: a simulated radio (`fake_radio.py`) and a headless test program (`Harness`)

Protocol details follow FlexLib, the FlexRadio
[smartsdr-api-docs wiki](https://github.com/flexradio/smartsdr-api-docs/wiki) and
[kc2g-flex-tools/flexclient](https://github.com/kc2g-flex-tools/flexclient).
