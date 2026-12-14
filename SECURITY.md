# Security policy

## Reporting a vulnerability

Please report security problems **privately**. Do not open a public issue, discussion or pull request.

Use GitHub private vulnerability reporting (Security Advisories):

1. Open the repository's **Security** tab.
2. Choose **Report a vulnerability**, or go to <https://github.com/installo/installo/security/advisories/new>.
3. Describe the problem, the affected version, and steps to reproduce. A minimal `installo.yaml` or MSI helps. Do not include real secrets or private keys.

We will acknowledge your report as soon as we can, usually within a few days, keep you informed, and credit you in the advisory if you want. Please give us a reasonable time to fix the issue before you disclose it.

## What is in scope

- The `installo` tool and the libraries in this repository, including the native custom action DLL and the Embedded UI DLL that are written into packages.
- Packages that Installo builds, when the weakness comes from what Installo generates (for example a permission or sequencing default that makes a package unsafe).
- The build, release and GitHub Action files in `.github/`.

Out of scope: problems in third-party products or in the Windows Installer itself, and weaknesses that need an attacker who already has administrator rights on the build or target machine.

## Supported versions

Installo is pre-1.0. Security fixes go into the latest release only.

| Version | Supported |
|---|---|
| Latest release | Yes |
| Older releases | No |

## Safe use

See [docs/security.md](docs/security.md) for signing order, permission linting, DLL planting and how to handle secrets in CI.
