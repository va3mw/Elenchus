# Changelog

Version numbers are MAJOR.MINOR.PATCH. While MAJOR is 0 the program is still changing:
MINOR goes up for new features and PATCH for fixes only.

## 0.22.0 (2026-12-30)

- The Start menu folder is now **VA3MW Tools**, shared with my other programs, instead of Flex Radio.
  An installed copy moves its shortcuts by itself after the update

## 0.21.0 (2026-12-21)

- New row of internet flags: `wan_connected` from the radio's discovery broadcast, and `enabled`,
  `server_connected`, `radio_authenticated`, `server_failure` and `server_retry_s` from its `wan` status.
  Each is green or red, and a verdict box says whether they make sense together, for example MISMATCH
  when the broadcast says there is no internet but the radio is connected to SmartLink
- The flags are logged at connect and when they change, as a warning if something looks wrong

## 0.20.2 (2026-12-14)

- The TX state tile is wider and its text smaller, so TRANSMITTING fits on one line

## 0.20.1 (2026-12-14)

- Graphs: PA temperature moved to the second tab, with fan speed and FPGA temperature. The tabs are bigger and coloured so they are easy to see
- New README and guide screenshot, taken on a real radio, showing the Mic peak tile and a mic overdrive alarm

## 0.20.0 (2026-12-14)

- Graphs now show the microphone level (MIC) and mic peak (MICPEAK) in dBFS
- The graph window has two pages: power, mic and PA temperature, then fan speed and FPGA temperature
- New Mic peak tile in the top row (the tiles are a little narrower to fit it). It flashes red for two seconds when the mic peak goes over 0 dBFS
- Mic overdrive is recorded: when the mic peak goes over 0 dBFS an alarm entry is logged and the 30 seconds either side are saved, the Mic peak graph gets a red flag, and the transmit summary shows the max mic peak with MIC OVERDRIVE
- A program icon for the exe, the desktop and Start menu shortcuts, and the window title bar. `tools/make_icon.py` draws it

## 0.19.1 (2026-12-14)

- The PA fault status bits are now named: Overcurrent (a hardware fault), load resistance, SWR,
  temperature, modulator, return loss, load R and QSK timeout. Any other bit still shows as unknown
  and can be reported. See the README

## 0.19.0 (2026-12-14)

- Power Genius XL and Tuner Genius XL readings from the radio's relayed meters: a second row of
  tiles (PGXL power, SWR, drive, drain current and temperature; TGXL power and SWR), and
  their peaks in the transmit log entries. Thanks to the AetherSDR project for documenting
  how the radio relays them, see the README for the reference

## 0.18.4 (2026-12-13)

- The graphs show a red line at each fault, labelled with its log entry number

## 0.18.3 (2026-12-13)

- Aurora radios no longer show PA volts, which is not a valid reading there: the main tile,
  transmit log entries, power test gauge and power test report leave it out

## 0.18.2 (2026-12-13)

- Transmit log entries show the transmit frequency
- Copying log entries says how many were copied

## 0.18.1 (2026-12-11)

- Help and README explain why power can differ from band to band

## 0.18.0 (2026-12-11)

- **Power test**: band by band output test into a dummy load, with confirmations, live
  gauges, a practice mode and a report to paste into a support ticket. This is the first
  feature that transmits
- The test ends if SWR rises by 0.3 or more, in case the dummy load is failing
- **Past tests**: every power test is saved by date, time and serial number
- Tune power and RF power shown for transmissions no longer pick up another band's stored
  setting
- The transmit started and ended log entries now show the **mode** (USB, CW, DIGU and so on)

## 0.17.0 (2026-12-11)

- Set your own **power alarm limits** under Help
- The reflected power alarm now starts at 15% (was 30%). The limits are now program settings,
  not dictionary entries
- The note box now says how to attach a note to a log entry

## 0.16.0 (2026-12-11)

- **Power alarms**: a red log entry and a mark on the graph when forward power sags or
  reflected power climbs across transmit cycles. Your own changes to power, antenna,
  frequency and so on are not treated as faults

## 0.15.0 (2026-12-11)

- **Clean up logs**: zip old session logs into an archive folder, or delete them. Elenchus
  offers this when the logs pass 500 MB, or monthly when some are over 30 days old

## 0.14.0 (2026-12-11)

- **Install on this computer**: a desktop shortcut, a **Flex Radio** folder in the Start
  menu and an entry in Windows' installed apps, with a matching remove option
- **Help** is now a menu holding the guide, install, remove and About
- Temperatures in **Celsius or Fahrenheit** (Help, then Temperature units)

## 0.13.0 (2026-12-11)

- **Report new codes** button: sends unknown codes, and alarms you have added, to the author
  as a GitHub issue, after showing you the text
- Your own alarms go in `dictionary.user.json`, which updates never replace. Earlier edits to
  `dictionary.json` that an update set aside are carried into it
- Download count shown in the README

## 0.12.0 (2026-12-11)

- **About** box with the version and authors
- **Help** rewritten as a formatted page, with an explanation of the name
- Screenshot added to the README

## 0.11.1 (2026-12-11)

- A typing mistake in a hand-edited `dictionary.json` no longer stops the program from
  starting. The built-in dictionary is used and the log says why
- Closing the window while an update is downloading now cancels the update
- Code tidied up

0.9.0 to 0.11.0 were test builds and were not released.

## 0.11.0 (2026-12-11)

- A bar across the top now holds **Open log folder**, **Check for update**, **Fix firewall**
  and a new **Help** window (also F1)

## 0.10.0 (2026-12-11)

- **Fix firewall** button: adds the Windows Firewall rule for you, after Windows asks for
  administrator permission
- **Check for update** button: downloads the latest release from GitHub, verifies it,
  installs it and restarts
- The graph window now also plots forward and reflected RF power
- The "Transmit started" entry now shows the transmit antenna
- A note attached to an entry is now listed directly under that entry, not at the bottom

## 0.8.0 (2026-12-11)

- Antenna tuner (ATU) status is logged at connect and on every change, with a warning for a
  failed tune, and is included in each transmit summary

## 0.7.0 (2026-12-11)

- **Graphs** button: a separate window plotting fan speed, FPGA temperature and PA temperature
  over the last 5, 15 or 60 minutes, with transmit periods shaded

## 0.6.0 (2026-12-11)

- Each transmission now ends with a health summary: source, duration, peak forward power,
  maximum SWR, PA and FPGA temperature and fan speed, and minimum PA volts
- The version number is shown in the window title and written to the log

## 0.5.0

- First published version
