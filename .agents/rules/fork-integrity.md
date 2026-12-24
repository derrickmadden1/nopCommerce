---
description: Fork integrity rules for resolving upstream nopCommerce merge conflicts and post-merge .NET 11 build failures on sync/upstream-* branches.
---

# Fork Integrity Rules (derrickmadden1/nopCommerce)

When resolving upstream merge conflicts (`zdiff3` markers) or post-merge `.NET 11` build/test failures on `sync/upstream-*` branches (flowing `upstream/develop` -> `develop` -> `main`):

1. **Preserve Custom Plugins, Themes & Endpoints:**
   - Never delete or revert custom plugins under `src/Plugins/` (e.g., shoppable hero banner widget, sliding tile puzzle widget, custom discount requirement rules) or custom endpoints (`.ics` calendar generation).
   - Ensure all custom plugin projects remain referenced in `src/NopCommerce.sln` and target `net11.0`.

2. **How to Read `zdiff3` Conflict Markers:**
   - `<<<<<<< HEAD` = Our fork's current implementation.
   - `||||||| merged common ancestors` = Original nopCommerce code before both sides changed it.
   - `=======` to `>>>>>>> upstream/develop` = Upstream's new changes.
   - Combine upstream bug fixes/refactorings with our fork's custom hooks rather than blindly accepting one side.

3. **Package & Project Files (`.csproj` & `src/Directory.Build.props`):**
   - Accept upstream NuGet version bumps in core `.csproj` files (and shared build properties in `src/Directory.Build.props`).
   - Align custom plugin `.csproj` package references as needed so the solution builds cleanly without package downgrade errors (`NU1605`).

4. **Mandatory Verification Before Pushing:**
   - Confirm zero conflict markers remain across tracked files — note that WIP conflict commits leave `git status` clean, so run:
     - `git grep -n -E '^(<<<<<<<|=======|>>>>>>>|\|\|\|\|\|\|\|)'` (must return no matches)
     - `git diff --check`
   - Run `dotnet build src/NopCommerce.sln -c Release` and `dotnet test src/NopCommerce.sln -c Release` before pushing back to `origin`.
