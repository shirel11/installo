## What and why

<!-- A short description of the change and the problem it solves. Link the issue: Fixes #123 -->

## Checklist

- [ ] `dotnet build Installo.slnx` succeeds with no warnings (warnings are errors).
- [ ] `dotnet test Installo.slnx` passes, and I added or updated tests for the change.
- [ ] Tests are deterministic and do not touch the real system (no installs, temp files cleaned up).
- [ ] Public types have XML doc comments.
- [ ] New diagnostics use the right `INS` range and are listed in `docs/diagnostics.md`.
- [ ] If I changed `schema/installo.schema.json`, I ran `tools/generate-yaml-reference.ps1` and committed `docs/yaml-reference.md`.
- [ ] I updated the docs and `CHANGELOG.md` (Unreleased section) when behavior changed.
- [ ] No em dash characters anywhere in code, comments, docs or commit messages (use a hyphen, a colon or a new sentence).
- [ ] No secrets, certificates or private keys are included.
