# Changelog

Version numbers are MAJOR.MINOR.PATCH. While MAJOR is 0 the program is still changing:
MINOR goes up for new features and PATCH for fixes only.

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
