# Requirements

The `requirements:` section stops the install early, with a clear message, when the computer does not fit the product. Every key is optional and has a sensible default. Each requirement becomes one launch condition; the message is generated in the product language (English, or Hebrew when `product.language` is 1037) unless you write your own.

```yaml
requirements:
  windows: "10.0.17763"        # or 10, 11, server2019 ...
  architecture: x64            # x64 | arm64 | x86
  admin: true
  memoryMb: 2048
  installed:
    - name: "Contoso Runtime"
      registry: 'HKLM\Software\Contoso\Runtime@Version'
      minVersion: "2.0"
    - name: "Legacy Agent"
      file: '[ProgramFilesFolder]Legacy\agent.exe'
      present: false           # must NOT be installed
      message: "Remove Legacy Agent first."
  custom:
    - condition: 'VersionNT64 AND NOT MsiNTProductType=1'
      message: "Windows Server only."
```

| Key | Meaning |
|---|---|
| `windows` | Minimum Windows. A version (`10.0.17763`, `6.1`) or an alias: `7`, `8`, `8.1`, `10`, `11`, `server2008r2`, `server2012`, `server2012r2`, `server2016`, `server2019`, `server2022`, `server2025` (INS1077). Checks `VersionNT` and `WindowsBuild`. |
| `architecture` | `x64` is 64-bit Windows (ARM64 Windows runs x64 programs and passes), `arm64` is Windows on ARM64, `x86` is 32-bit Windows only. Default: nothing extra, `platform` already decides. A 64-bit package cannot require `x86` (INS3072). |
| `admin` | The installer must run elevated (`Privileged`). A per-user package never does (INS1086). |
| `memoryMb` | Minimum physical memory in MB (`PhysicalMemory`), 1 to 4194304 (INS1078). |
| `installed` | Products, runtimes or files that must exist, or must not when `present: false`. Use exactly one of `registry`, `file`, `product` (INS1079, INS1084). `minVersion` is up to four numbers (INS1085). `message` is optional. |
| `custom` | Raw MSI conditions that must be true (INS1087). |

## How `installed` finds things

| Source | Search | `minVersion` compares |
|---|---|---|
| `registry: HKLM\Key@Value` | RegLocator (the 64-bit view for 64-bit packages). Without `@Value` the key itself is checked. | the text of the value, as versions |
| `file: [ProgramFilesFolder]Dir\a.exe` | DrLocator and Signature. The path starts with a `[PROPERTY]` or a drive letter. | the file version |
| `product: {upgrade code}` | detect-only Upgrade row (FindRelatedProducts) | the product version |

The result is stored in a secure public property `INSTALLO_REQ1`, `INSTALLO_REQ2`, ... in list order. AppSearch runs before LaunchConditions.

## Rules of the generated conditions

- Every condition is written as `Installed OR (...)`, so a product that is already installed can still be repaired and removed on a computer that no longer meets it.
- A condition and a message are at most 255 characters (INS3073). Two requirements cannot produce the same condition (INS3074).
- `custom` conditions are the escape hatch: the build adds `Installed OR (...)` around yours.

## Import

Simple launch conditions of an imported WiX source or MSI (standard properties only, such as `VersionNT >= 601`) become `requirements.custom`. A condition that reads a property set by a search or a custom action is reported as not imported, because the property would be empty and the install would always stop.
