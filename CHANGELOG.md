# WindowFall changelog

## v0.1.0 (unreleased)

WindowFall started from [Osmantic/ODS at 12ae9854](https://github.com/Osmantic/ODS/commit/12ae9854) (`66d33e7`). The Windows installer now downloads this fork (`ee7c4e2`).

### Dashboard

- Redesigned the home screen, model cards and live readings. Added six accent colors, a customizable smooth cursor and a demo with sample data (`9178ec8`).
- Reduced idle rendering work by stopping idle animations and replacing live wallpaper blur with pre-blurred images (`9178ec8`).

### Windows

- Added Pilot, a local agent that can operate Windows apps from typed or spoken requests using Claude Code. Added live progress and a desktop control bar (`2cdad64`, `c740a35`, `2883f68`).
- Removed Pilot's full access mode and made closing the bar or window stop the task, microphone and running commands (`575ca31`).
- Made setup select a free port when Ollama for Windows already occupies port 11434 (`2cdad64`).
- Fixed the release bootstrap test on Windows PowerShell 5.1 by keeping PowerShell 7 modules out of the test session (`2fe88f8`).

### Security

- Updated the dashboard to `react-router-dom` 7.18.8 for GHSA-2rq8-3rm6-2w8f and GHSA-qhgm-jj2j-75wj (`2fe88f8`).
- Pinned Courier's `lxml_html_clean` to 0.4.7 for CVE-2026-141555 and regenerated the public bundle (`66336e4`, `c54ec20`, `6746047`).
- Added a dashboard API audit exception for Pillow's ImageMath advisory, CVE-2026-137940. No fix was available at the time, and WindowFall does not use ImageMath (`f87e6d2`).
