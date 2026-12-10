# Third-party notices

FanMaxxxing itself is MIT-licensed (see [LICENSE](LICENSE)). The installer and the
self-contained `FanMaxxxing.exe` also include the following third-party components,
each under its own license:

| Component | License | Source |
|---|---|---|
| LibreHardwareMonitorLib 0.9.6 | MPL-2.0 | https://github.com/LibreHardwareMonitor/LibreHardwareMonitor |
| BlackSharp.Core, DiskInfoToolkit, RAMSPDToolkit-NDD (LibreHardwareMonitor dependencies) | MPL-2.0 | https://github.com/Blacktempel |
| HidSharp 2.6.4 | Apache-2.0 | https://software.seekye.com/hidsharp |
| Mono.Posix.NETStandard | MIT | https://github.com/mono/mono |
| .NET 8 runtime and System.* packages | MIT | https://github.com/dotnet/runtime |
| PawnIO 2.2.0 installer (`PawnIO_setup.exe`, official and unmodified) | GPL-2.0 (with linking exception) | https://github.com/namazso/PawnIO |

The MPL-2.0 components are used unmodified, as NuGet packages; their source code is at
the links above. PawnIO is shipped as a separate program, not linked into FanMaxxxing:
details in [`third_party/PawnIO`](third_party/PawnIO/README.md).

The installer is built with [WiX Toolset](https://wixtoolset.org/) (MS-RL), which is only
a build tool and is not part of FanMaxxxing.

FanMaxxxing does **not** include or require FanControl, SpeedFan or Argus Monitor. It only
detects whether they are running, to warn you that two fan programs would fight over the
same chip.
