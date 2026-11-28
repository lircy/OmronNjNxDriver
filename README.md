# OmronNjNxEipDriver

A .NET Framework communication driver for Omron NJ/NX series PLCs over EtherNet/IP (CIP), shipped as a prebuilt library with a console demo and a WinForms demo.

- Target framework: .NET Framework 4.0 (buildable with VS2017+)
- Namespace: `OMRON_EIP_NJ_NX_SERIES`
- Default port: TCP 44818

## Package Layout

```
OmronNjNxEipDriver.sln                    Solution file
├─ Lib\                                   Prebuilt assemblies
│  ├─ OmronNjNxEipDriver.dll              Driver library (namespace: OMRON_EIP_NJ_NX_SERIES)
│  └─ Net4x.Extensions.Logging.Abstractions.dll   ILogger abstraction dependency
├─ TestOmronNjNxEipDriver.Console\        Console demo
└─ TestOmronNjNxEipDriver.GUI\            WinForms demo
```

## Key Features

- **Lazy symbol tree**: trees loaded from the PLC or a Sysmac Studio `.smc2` project expand on demand — initial load in milliseconds even for large projects. Struct arrays are fully lazy: element member subtrees are built on the fly when `Browse` expands them.
- **Batched read/write**: automatic payload grouping per request and tag handle caching. Supports 1D/2D/3D array elements, `STRING[n]`, and struct members addressed by full path.
- **Robustness**: request-response fully serialized under a lock (one driver instance is safe to share across threads), stale-response rejection, remote-close detection, line-down detection via KeepAlive, configurable per-request timeout (`RequestTimeoutMs`, default 2000 ms).
- **Per-instance error ledger**: read/write return `false` with `LastErrorCode` / `LastErrorText` instead of throwing.
- **Logging via ILogger injection**: assign the public `Logger` property — it takes effect immediately; when unset, logging is silently discarded (NullLogger).
- **IDisposable**: `Dispose()` aliases `Disconnect()` — releases the link, keeps the symbol tree, and the instance can be reconnected.

## Quick Start

```csharp
using OMRON_EIP_NJ_NX_SERIES;

var driver = new OmronNjNxEipDriver();
// driver.Logger = new MyLogger();        // optional: inject Microsoft.Extensions.Logging.ILogger

bool ok = driver.Connect("192.168.0.1", 44818);   // true = success

// Offline symbol tree (.smc2 project), or online from the PLC
ok = driver.LoadSymbolsFromFile("project.smc2");  // or: driver.LoadSymbolsFromPLC()

// Browse the tree: null = top level; pass a node's SymbolPath to expand it
List<SymbolNode> groups = driver.Browse(null);
List<SymbolNode> leaves = driver.LoadAllSymbolicInfo();   // all leaf symbols

// Batch read
var names = new List<string> { "HMI_Start", "HMI_Stop" };
List<PValue> values;
ok = driver.Read(names, out values);       // values[i].ToString() shows the value

// Write
ok = driver.Write("HMI_Start", PValue.Create(VarType.BOOL, true));
ok = driver.Write("HMI_Speed", PValue.Create(VarType.REAL, 12.5));

driver.Disconnect();                       // idempotent; Dispose() is equivalent
```

## API Reference

### OmronNjNxEipDriver — Methods

| Member | Description |
|---|---|
| `bool Connect(string host, int port = 44818)` | Establish TCP + CIP connection; `true` on success |
| `void Disconnect()` | Disconnect and release the link (idempotent; `Dispose()` is equivalent) |
| `bool LoadSymbolsFromPLC()` | Load the symbol tree online from the PLC |
| `bool LoadSymbolsFromFile(string path, bool includeUnpublished = false)` | Load the symbol tree from a Sysmac Studio `.smc2` project |
| `List<SymbolNode> Browse(string symbolPath)` | Expand one level of the tree (`null` = top level; lazy loading) |
| `List<SymbolNode> LoadAllSymbolicInfo()` | Fully expand and return all symbols |
| `bool Read(List<string> names, out List<PValue> values)` | Batch read |
| `bool Write(string name, PValue value)` | Single write (`PValue.Create(VarType.X, val)`) |
| `bool Write(List<string> names, List<PValue> values)` | Batch write |
| `bool WriteByText(string name, string text)` | Write by text, auto-parsed to the symbol type |

### OmronNjNxEipDriver — Properties

| Member | Description |
|---|---|
| `bool IsConnected` | Connection state |
| `DeviceInfo DeviceInformation` | Device info (available after Connect) |
| `int LastErrorCode` / `string LastErrorText` | Per-instance result of the last operation |
| `ILogger Logger` | Optional logging injection (NullLogger when unset) |
| `LogLevel MinimumLogLevel` | Minimum log level forwarded to `Logger` |
| `int RequestTimeoutMs` | Per-request timeout (default 2000 ms) |
| `ReconnectOptions Reconnect` | Auto-reconnect config: `Enabled` / `MaxRetries` / `InitialDelayMs` / `MaxDelayMs` / `Multiplier` |
| `int ReconnectAttempts` | Reconnect attempt counter |
| Events `ConnectionLost` / `Reconnecting` / `Reconnected` | Reconnect notifications (background thread; UI must marshal) |

### SymbolNode (tree node / symbol)

| Member | Description |
|---|---|
| `string Name` / `string SymbolPath` | Node name / full symbol path |
| `VarType Datatype` | Data type |
| `bool IsContainer` | `true` for groups / structs / arrays that can be expanded further |
| `AccessRight Access` | Access right (read / write / none) |

## Building

Open `OmronNjNxEipDriver.sln` in Visual Studio 2017+ and build; or from the command line:

```
MSBuild OmronNjNxEipDriver.sln /p:Configuration=Debug
```

Both demo projects reference the prebuilt assemblies in `Lib\`.

## Test Demos

**Console** (`TestOmronNjNxEipDriver.Console.exe`):

```
TestOmronNjNxEipDriver.Console.exe <host> [port=44818] [symbolFile]
```

Connects to the PLC, loads the symbol tree (offline `.smc2` project when `symbolFile` is given, otherwise online from the PLC), prints the top-level symbol groups, sample-reads up to 8 readable leaf variables, then disconnects. Read-only demo — write examples are shown as comments at the end of `Program.cs`.

**GUI** (`TestOmronNjNxEipDriver.GUI.exe`): enter host/port in the connection area -> load a `.smc2` project or fetch the online tree -> pick variables in the tree (lazy expansion) -> single-point read/write/write-by-text. Driver logs are written to the log area through the injected ILogger.

Online features (online tree / read & write) require a real NJ/NX PLC; loading a `.smc2` project works fully offline.

## Notes

- Tag names are case-insensitive.
- Variables are addressed by full symbolic path (e.g. `Program:MainProg1.local_bool1`, array elements `arr[0,1]`, struct members `struct.member`).