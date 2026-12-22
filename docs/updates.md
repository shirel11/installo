# Built-in updates

An optional `updates:` section installs a small updater, `Installo.Updater.exe`, together with your product. The updater reads a **signed JSON feed** over https, and when a newer version exists it downloads the MSI, checks it, and runs it as a **major upgrade**. There is no server to run: the feed and the MSI are plain files. GitHub Releases, Azure Blob Storage or any file server will do.

Nothing runs by itself: no service, no scheduled task. Your application decides when to ask (see [Using it from your application](#using-it-from-your-application)).

## In the YAML

```yaml
updates:
  feed: https://downloads.example.com/acme/stable/feed.json
  channel: stable          # optional, default stable
  checkOnStart: true       # optional, default true: the app is meant to ask at start
  publicKey: keys/update.pub.pem   # PEM public key, relative to the YAML file
```

| Key | Meaning |
|---|---|
| `feed` | https address of the feed. The signature is read from the same address plus `.sig`. Plain `http` is refused (`INS1250`). |
| `channel` | Channel the product follows, for example `stable` or `beta`. The feed must be for the same channel, so keep one feed file per channel. |
| `checkOnStart` | Stored in the updater configuration so the application knows it should ask at start. The updater does not start by itself. |
| `publicKey` | Public key file (PEM) that verifies the feed signature: **ECDSA P-256** or **RSA 2048 bits or more**. A file with a private key is refused (`INS3250`). |

The build adds the **Updater** folder to the install directory:

| File | Purpose |
|---|---|
| `Updater\Installo.Updater.exe` (and the files it needs) | The updater. |
| `Updater\installo-updater.json` | Settings written by the build: product name, channel, feed address, installed version, upgrade code, the text of the public key, `requireSignedMsi`, `requireNumberedFeed` (always `true`) and `checkOnStart`. |

`requireSignedMsi` is `true` when the project has a `signing` section: the updater then also requires a valid Authenticode signature on the downloaded MSI.

The build looks for the built updater in `INSTALLO_UPDATER_DIR`, then in the `updater` folder next to the tool, then in `src\Installo.Updater\bin\...` of a source checkout. Without it the build fails with `INS3251`.

The `updater` folder next to the tool holds a **self-contained** updater (one file, trimmed, about 15 MB, win-x64), so the customer machine needs no .NET runtime. Building the tool from source publishes it there; `-p:UpdaterSelfContained=false` copies a small framework-dependent updater instead, which needs the .NET 10 runtime on the customer machine. To publish it yourself:

```
dotnet publish src/Installo.Updater -c Release --self-contained -o artifacts/updater
set INSTALLO_UPDATER_DIR=artifacts\updater
```

Sign the files in that folder with your certificate before building. The build does not sign them (`INS4251`).

## The feed

A feed is a UTF-8 JSON file, one per channel:

```json
{
  "product": "Acme Agent",
  "channel": "stable",
  "version": "1.4.0",
  "msiUrl": "https://downloads.example.com/acme/Acme-Agent-1.4.0-x64.msi",
  "sha256": "9f2b0c5e7a1d4c3b8e6f0a2d4c6e8b0a1c3e5f7a9b1d3f5a7c9e1b3d5f7a9c1e",
  "size": 18273645,
  "releaseNotes": "Faster start. Fixes a crash when the network is down.",
  "minimumVersion": "1.0.0",
  "sequence": 1800000000,
  "expires": "2028-01-15T08:00:00Z"
}
```

| Field | Required | Meaning |
|---|---|---|
| `product` | yes | Product name. Must equal the installed product name (case-insensitive). |
| `channel` | yes | Must equal the channel of the product. |
| `version` | yes | Version of the MSI: digits and dots, 2 to 4 parts (`1.4.0`). |
| `msiUrl` | yes | https address of the MSI. |
| `sha256` | yes | SHA-256 of the MSI, 64 hex characters. |
| `size` | no | Size of the MSI in bytes. When present, the download is cut off beyond it and a different size is an error. |
| `releaseNotes` | no | Plain text. |
| `minimumVersion` | no | Lowest installed version that may update straight to this release. A lower installed version is told to install that version first. |
| `rollback` | no | `true` allows this release to replace a **newer** installed version. Without it a lower version is never installed. |
| `sequence` | for products built now | Whole number that grows with every feed you publish on the channel. `installo feed` writes the current time (Unix seconds). |
| `expires` | for products built now | UTC time after which the feed is refused. `installo feed` writes one year from now. |

Unknown fields are ignored, so the format can grow. Updaters from before `sequence` and `expires` existed ignore both.

### Old feeds: `sequence` and `expires`

The signature of an old feed stays valid forever, so somebody who controls the server or the network could serve it again: to hide a new version, or to bring back an old rollback. These rules stop that:

- A feed past its `expires` time is refused. **Publish the feed again before it expires**, also when there is no new version: run `installo feed` with the same MSI. A computer with a wrong clock sees the same error.
- The updater remembers the highest `sequence` it has seen, per product, channel and public key, in `%LocalAppData%\Installo\UpdateFeeds` of the user who runs it. A lower number is refused; the same number is fine.
- A product built with this version refuses a feed that has no `sequence` or no `expires`, also on the first check of a user (`requireNumberedFeed` in its configuration). So a feed from before these fields existed can never come back. Use `installo feed` of the same version or newer to publish.
- A product built earlier, without that setting, still accepts such feeds: one without `expires` does not expire, and one without `sequence` is accepted until that user's updater has seen a feed with a number.
- The first check of a user has no number to compare with, so until then an older feed that **has** both fields is refused only after its `expires` time. Give a feed with `rollback: true` a short life: publish a normal feed as soon as the rollback is over.

**To roll back**, do not upload an old `feed.json` again: its number is lower, so updaters refuse it. Write a new feed for the old MSI, which gets a new number:

```
installo feed out/Acme-1.3.2-x64.msi --rollback --url https://downloads.example.com/acme/Acme-Agent-1.3.2-x64.msi --key-env UPDATE_SIGNING_KEY -o publish/feed.json
```

**If a feed with a far too high number was published**, updaters that saw it refuse every later feed with a normal number. `installo feed` never writes one (it uses the clock, and a number above the current time is an error), but a wrong build server clock or another tool can. To recover, either:

- publish feeds with a number above it, written and signed with your own tool, until the clock passes that number; or
- ship a release with a new key pair or another `channel` by other means (the number is remembered per product, channel and key), and use that from then on.

### The signature (detached file)

The signature is a **detached file** next to the feed: `feed.json` and `feed.json.sig`. The `.sig` file holds one line of base64.

- The bytes of `feed.json` are signed **exactly as they are**. There is no canonical form: publish the file byte for byte as `installo feed` wrote it, and do not re-save or re-format it.
- ECDSA P-256 keys sign SHA-256 in the fixed-size form (r followed by s, 64 bytes). RSA keys sign SHA-256 with PKCS#1 v1.5. The type of the public key in the product decides which one is checked, so there is no algorithm field to attack.
- The private key stays with you. It is never part of the project and never stored by Installo.

Generate a key pair once (OpenSSL example):

```
openssl ecparam -name prime256v1 -genkey -noout -out update.key.pem
openssl pkcs8 -topk8 -nocrypt -in update.key.pem -out update.key.pk8.pem
openssl ec -in update.key.pem -pubout -out update.pub.pem
```

Commit `update.pub.pem`. Keep `update.key.pk8.pem` in your CI secret store.

### Writing and signing the feed

`installo feed` reads the version, the product name, the SHA-256 and the size from the built MSI, writes `feed.json` and `feed.json.sig`:

```
installo feed out/Acme-1.4.0-x64.msi --url https://downloads.example.com/acme/Acme-Agent-1.4.0-x64.msi --key-env UPDATE_SIGNING_KEY --channel stable --notes-file CHANGES.md -o publish/feed.json
```

The private key comes from an environment variable (its **name** is passed with `--key-env`; the value is the PEM text) or from a file (`--key-file`). See [the CLI reference](cli.md#installo-feed). Then upload `feed.json`, `feed.json.sig` and the MSI to the addresses you used.

## What the updater checks

Every step must pass. If one fails, nothing is installed and the message says which one.

1. The feed address and the MSI address are https. Redirects that leave https are refused.
2. The feed signature matches the public key of the product.
3. The feed is for this product and this channel.
4. The version is newer. An older version is refused unless the feed says `rollback: true`. The same version means nothing to do. A `minimumVersion` above the installed version is refused with a message.
5. The feed has a `sequence` and an `expires` time (products built now), is not expired and not older than one seen before ([rules](#old-feeds-sequence-and-expires)).
6. The MSI is downloaded to a new folder in `%TEMP%` and its size and SHA-256 must match the feed.
7. The file is then **held open** (others may read it, nobody may change, rename or delete it). The SHA-256 is checked again on that open file, and with a `signing` section the Authenticode signature is checked on it (`WinVerifyTrust`, no revocation download, so it works offline). The installer starts from that same file and gets a copy of the open handle, so the lock lasts until `msiexec` ends, also when the updater ends first.
8. With a `signing` section the **publisher** (common name and organization of the signing certificate) must also be the one that signed the installed product, read from the package Windows Installer keeps of it. A renewed certificate with the same names is fine. An installed certificate that has expired is fine too: only the names are compared, and that package is in a folder only administrators can write. When the names cannot be read (the installed package was built with a `signing` section but not signed, or cannot be found) nothing is installed. If your company name in the certificate changes, the updater refuses the new packages: customers install that one release by hand. Without a `signing` section the check does not exist, and `--update` says so.
9. `msiexec /i <msi> /qb` runs (`/qn` with `--silent`). The MSI of an Installo product is a major upgrade, so it replaces the old version.

Everything is verified before anything runs. The updater never runs a file it has not verified.

## Command line

```
Installo.Updater --check [--config <installo-updater.json>]
Installo.Updater --update [--silent] [--wait] [--config <installo-updater.json>]
```

| Mode | What it does |
|---|---|
| `--check` | Prints JSON and sets the exit code. Installs nothing. |
| `--update` | Checks, downloads, verifies and starts the installer. Shows the basic installer progress. |
| `--silent` | With `--update`: no installer window (`/qn`). |
| `--wait` | With `--update`: wait until the installer finished and report its result. Without it the updater waits up to 15 seconds after the installer started, then returns, so the product files can be replaced. The package stays locked until the installer ends. |

`--check` output (stdout):

```json
{
  "updateAvailable": true,
  "status": "available",
  "currentVersion": "1.3.2",
  "channel": "stable",
  "version": "1.4.0",
  "releaseNotes": "Faster start.",
  "rollback": false
}
```

`status` is `available`, `upToDate`, `downgradeRefused` or `error` (with `errorCode` and `error`).

| Exit code | Meaning |
|---|---|
| `0` | Up to date, or the installer ran successfully (including `1641` and `3010`, a restart is needed). |
| `10` | `--check`: a newer version is available. |
| `1` | A check or the download failed. Nothing was installed. |
| `2` | Wrong command line. |
| `3` | The installer ran and failed. |

## Using it from your application

Reference the small `Installo.Updates` library (`net8.0`, source in `src/Installo.Updates`). It runs the installed updater and reads its answer; it does no verification itself.

```csharp
using Installo.Updates;

var updater = new UpdaterClient();          // finds Updater\Installo.Updater.exe next to the app
if (updater.IsInstalled)
{
    UpdaterCheckInfo info = await updater.CheckAsync();
    if (info.UpdateAvailable)
    {
        // Show info.Version and info.ReleaseNotes, ask the user, then:
        updater.StartUpdate(silent: false);
        Environment.Exit(0);                // let the installer replace the files
    }
}
```

Apps in another language can run `Installo.Updater.exe --check` and read the JSON and the exit code (`10` means an update exists).

The same library has `UpdateChecker` (download and verify a feed), `UpdateFeed`, `FeedSignature` and `UpdaterConfig` for tools that want to work with feeds themselves.

## Security notes

- Trust comes from the **public key in the product** and, when you sign, the Authenticode signature. A feed or MSI that is changed on the server (or by a proxy) fails a check. An attacker who steals your feed private key can publish updates, so keep it in a secret store and rotate it by shipping a new public key in a release.
- Replay: an old but correctly signed feed cannot force a downgrade, because lower versions are refused unless that feed says `rollback: true`, and an old rollback feed is refused by its `sequence` or `expires` (see [the rules](#old-feeds-sequence-and-expires)).
- The updater and `installo-updater.json` are in the install directory. For a **per-machine** install only administrators can change them. For a **per-user** install the user can, so the build warns (`INS4252`).
- Without a `signing` section only the feed signature and the SHA-256 protect the download (`INS4250`). Sign your MSIs.
- Delta updates (MSP) and scheduled checks are not part of this version.
