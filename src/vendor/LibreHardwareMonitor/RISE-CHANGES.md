# LibreHardwareMonitor — Rise 2.0.4 source changes

Pinned upstream development commit: https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/tree/7faa1af1fb3c2c307186c60162035d42bf3b5a48
Date: 2026-09-07. This is newer than release v0.9.6, not an upstream stable release. Original licenses and notices are included. Changes to MPL-covered files remain under MPL-2.0 in this distribution.

- `PawnIo/PawnIo.cs`: failed Execute operations throw instead of returning zero-filled measurements; an unloaded module returns E_HANDLE from ExecuteHr; malformed/empty required responses are rejected; input copying respects inSize; failed module handles are disposed and load failures are exposed for diagnostics.
- `Hardware/CompositeSensor.cs`: a combined sensor is unavailable if any component is missing; incomplete sums are not complete measurements.
- `Hardware/Cpu/WindowsCpuCounter.cs`, `CpuLoad.cs`, `GenericCpu.cs`: Windows CPU load uses language-neutral PDH counters addressed by actual processor group and thread. Package-local arrays use consecutive indices, preserving socket/thread topology. Incomplete or failed counters produce null, not zero or a partial package average. Query handles are disposed. Unix behavior is retained upstream code and is outside this Windows product's test scope.
- `Hardware/Storage/StorageDeviceSensor.cs`, `StorageDevice.cs`: optional SMART values and counters return nullable values. Absent attributes do not become zero. New sensor values start unavailable.
- Build targets net10.0; redundant Registry and Threading.AccessControl dependencies and package generation are disabled. Informational version is `0.9.6-rise.2+7faa1af`.

Sensor definitions and hardware mappings come from the pinned upstream source. Signed PawnIO modules 0.2.11 are unmodified upstream binaries. Corresponding sources are provided in `third-party-source`. No guessed device/register mappings are added by Rise.

Validation includes synthetic topology/failure tests and live readings on one Ryzen 5 3600 / RTX 3060 Ti / ASRock B450M-HDV R4.0 PC. It does not establish compatibility with every CPU, board, GPU, controller, disk, firmware or Windows security configuration.
