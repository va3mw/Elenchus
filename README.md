# Elenchus

A read-only diagnostic logger for FlexRadio SmartSDR radios. Elenchus is the Socratic
method of cross-examination: question the radio until the fault shows itself.

**Status: 0.3, early testing.** Not an official FlexRadio product.

## Run

Double-click `Elenchus.exe`. Type the radio's IP address (your last one is filled in) and
press Enter, or pick a radio from the list. **Find radios** listens for broadcasts and also tries port
4992 across your PC's subnet and your last radio's subnet (private addresses only). To search
another subnet, type it as `192.168.1.x` first. **Mark** flags a moment you care about.
Type in the box under the events and press Enter to add your own note to the log.
Every entry is numbered. Select one or more first to attach the note to them.
Select rows (Shift or Ctrl click) and press Ctrl+C, or right-click, to copy them.
Events run oldest to newest; untick **Auto-scroll events** to hold your place while reading.
If Windows Firewall asks, allow it on private networks, or no meter data will arrive.

Elenchus sends only identification, subscription and ping commands. It never keys the radio.

## What you get (in `Documents\Elenchus\logs\<date-time>\`)

| File | Contents |
|---|---|
| `events.log` | Faults, warnings, markers and never-seen-before codes |
| `capture-NNN.log` | API lines and every meter sample, 30 s before and after an event |
| `traffic.log` | Every API line sent and received |
| `meters.csv` | Per-second last, min and max for each meter, with TX state |
| `meter-definitions.csv` | What the radio says each meter is |

Logs can contain your IP address, serial number, callsign and location.
Review them before posting publicly.

## Teaching it new codes

Edit `dictionary.json` next to the program: add message codes, interlock states and
reasons, or change `swrAlarm`. Send additions back as pull requests.

## Known unknowns

* What the individual `PASTAT` bits mean.
* Which meters each radio model reports.
* SmartLink is not supported. Use LAN or VPN.

## Related

Flex Fault Analyzer analyses 4992 traffic and writes PDF reports. Elenchus adds live
meters (UDP) and captures around each event.

## Build

Needs the .NET 10 SDK. Run `build.ps1`, or:

    dotnet publish src/Elenchus -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o publish

## Credits

Protocol details follow FlexLib 4.3.15, the FlexRadio
[smartsdr-api-docs wiki](https://github.com/flexradio/smartsdr-api-docs/wiki) and
[kc2g-flex-tools/flexclient](https://github.com/kc2g-flex-tools/flexclient) (MIT).
