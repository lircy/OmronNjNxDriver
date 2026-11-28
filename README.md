# OmronNjNxEipDriver

A .NET Framework communication driver for Omron NJ/NX series PLCs over EtherNet/IP (CIP), shipped with a console test demo and a WinForms test demo.

## Solution Layout

```
OmronNjNxEipDriver.sln                    Solution file
├─ OmronNjNxEipDriver\                    Core driver library (namespace: OMRON_EIP_NJ_NX_SERIES)
│  ├─ OmronNjNxEipDriver.cs               Main driver: connect/disconnect/read/write/symbol tree/KeepAlive
│  ├─ TcpClient.cs                        EIP-over-TCP transport (serialized request-response, drop detection)
│  ├─ Encapsulation.cs                    EIP/CIP packet building and parsing
│  ├─ PValue.cs                           Typed variable values (BOOL/INT/REAL/STRING/arrays, ...)
│  ├─ OmronSmc2File.cs                    Sysmac Studio project (.smc2) variable tree parser
│  ├─ OmronFileVarTreeNode.cs             File variable tree nodes, built-in library type member tables,
│  │                                      lazy-expansion hook for struct array elements
│  ├─ OmronGlobalVarTxtFile.cs            .txt variable export parser (kept; superseded by the .smc2 path)
│  ├─ ItemAddress.cs / VarTreeStructures.cs / EIPStructures.cs / TagHandleObj.cs
│  ├─ DeviceInfo.cs / CIPException.cs / SerialNumberGenerator.cs
│  ├─ Lib\Net4x.Extensions.Logging.Abstractions.dll   ILogger abstraction dependency
│  └─ 更新履历.txt                        Full change history (Chinese)
├─ TestOmronNjNxEipDriver.Console\        Console test demo
└─ TestOmronNjNxEipDriver.GUI\            WinForms test demo
```

## Key Features

- **Lazy symbol tree**: trees loaded from the PLC or a .smc2 project expand on demand — initial load in milliseconds even for large projects. Struct arrays are fully lazy: element member subtrees are built on the fly by a hook when `Browse` expands them, avoiding materialization of millions of nodes.
- **Batched read/write**: automatic payload grouping per request, tag handle caching, zero-allocation read-response parsing. Supports 1D/2D/3D array elements, `STRING[n]`, and struct members addressed by full path.
- **Robustness**: request-response fully serialized under a lock (one driver instance is safe to share across threads), stale/"ghost" response rejection by sequence check, remote-close detection, line-down detection after 3 consecutive KeepAlive failures, configurable per-request timeout (`RequestTimeoutMs`, default 2000 ms).
- **Logging via ILogger injection**: assign the public `Logger` property — it takes effect immediately; when unset, logging is silently discarded (NullLogger).

## Quick Start

### Using the Driver

```csharp
using OMRON_EIP_NJ_NX_SERIES;

var driver = new OmronNjNxEipDriver();
driver.Logger = new MyLogger();            // optional: inject Microsoft.Extensions.Logging.ILogger

uint status = driver.Connect("192.168.0.1", 44818);   // 0 = success
// Offline symbol tree: IntPtr root = driver.LoadSymbolsFromFile(@"project.smc2");
// Online symbol tree:  IntPtr root = driver.LoadSymbolsFromPLC();
// Browse children:      List<ItemAddress> children = driver.Browse(nodeHandle);

var names = new List<string> { "HMI_Start", "HMI_Stop" };
List<PValue> values;
ushort st = driver.Read(names, out values);            // 0 = success; DisplayText shows the value
st = driver.Write("HMI_Start", PValue.Create(OmronVarType.BOOL, true));
driver.Disconnect();
```

### Building

Open `OmronNjNxEipDriver.sln` in Visual Studio 2017+ and build; or from the command line:

```
MSBuild OmronNjNxEipDriver.sln /p:Configuration=Release
```

### Test Demos

**Console** (`TestOmronNjNxEipDriver.Console.exe`):

```
TestOmronNjNxEipDriver.Console.exe <host> [port=44818] [symbolFile]
```

Connects to the PLC, loads the symbol tree (offline `.smc2` project when `symbolFile`
is given, otherwise online from the PLC), prints the top-level symbol groups,
sample-reads up to 8 readable leaf variables, then disconnects. Read-only demo —
write examples are shown as comments at the end of `Program.cs`.

**GUI** (`TestOmronNjNxEipDriver.GUI.exe`): enter host/port in the connection area -> load a project (.smc2) or fetch the online tree -> pick variables in the tree (lazy expansion) -> single-point read/write/write-by-text -> "Smoke" runs batch-read comparison and BOOL round-trips on a background thread. Driver-internal logs are written to the log area through the injected ILogger.

Online features (online tree / read & write) require a real NJ/NX PLC; loading a `.smc2` project works fully offline.

## Notes

- The driver exposes a native handle-style API and is not bound to any unified driver contract layer. Tag names are case-insensitive.
- For the full evolution and fix history, see `OmronNjNxEipDriver\更新履历.txt` (in Chinese).
