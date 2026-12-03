# PawnIO

`PawnIO_setup.exe` is the official, unmodified installer of **PawnIO 2.2.0** by namazso,
downloaded from <https://github.com/namazso/PawnIO.Setup/releases/tag/2.2.0>.

- Signed by: namazso.eu (GLOBALTRUST code signing), timestamped by Microsoft.
- SHA-256: `1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032`
  (FanMaxxxing checks this hash before running it, see `src/FanMaxxxing/Core/PawnIoDriver.cs`).

PawnIO is the kernel driver LibreHardwareMonitor uses to read CPU temperatures and control
motherboard fans. FanMaxxxing embeds this installer and runs it with `-install -silent`
(from the MSI, or from the app when the driver is missing or older).

## License

PawnIO is licensed under the **GNU General Public License v2.0** (with a linking exception),
not under FanMaxxxing's MIT license. Source code: <https://github.com/namazso/PawnIO>.
It is redistributed here unmodified, as a separate program; FanMaxxxing only talks to the
driver through LibreHardwareMonitor.

## Updating

1. Download the new `PawnIO_setup.exe` from the official releases and check its signature.
2. Replace the file here.
3. Update `BundledVersion` and `BundledSha256` in `PawnIoDriver.cs` and the hash above.
