# Project safeguards

- Maintain this repository as a source checkout. Leave the user and system environment, including PATH, unchanged. Do not write registry values, login profiles or persistent tool paths. Preserve the machine's SDK and game dependencies.
- Run `BuildSafety/Invoke-Guarded.ps1 -SelfTest` before any task that could invoke the .NET SDK directly or indirectly. Only the same protected entry point may launch reviewed project tasks after that check passes. See [Development](docs/Development.md).
- The entry point runs a separate child process with a stable CLI home. It disables global tool path registration and developer certificate generation. Do not bypass these controls, run old scripts or launch nested tasks that clear the protections. If the check fails, stop the affected work and report the cause. Never repair PATH automatically.
- Default to static analysis. Keep this checkout disconnected from running matches. Do not issue game orders, replace installed plugins or change user saves. Live work requires separate authorization and an independent protected workflow.
- Before committing, review the actual index and follow the [release checks](SECURITY.md). Keep credentials, active provider settings, game files, telemetry, saves and backups out of Git objects.

## Public releases

The maintainer extracts reviewed changes from sealed releases that passed their planned checks. Use a separate full checkout for publication. Never copy an entire live workspace into this repository.

Keep verified releases on `main`. Give each engineering revision an annotated `sr<stage>-r<revision>` tag. Track protocol versions separately. Document verification scope and distinguish static checks, offline validation and results observed in the running game.

Check the target repository, index and full history before publication. After pushing, compare the remote commit, tag target and full tree with the local records. Stop publication and report conflicts or sensitive content without disclosing values. Never replace a published tag.
