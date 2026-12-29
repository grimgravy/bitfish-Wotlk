# Build Bitfish on GitHub (GitHub Actions)

GitHub lends a Windows computer, compiles Bitfish there
(`Bitfish.csproj`, .NET Framework 4.7.2, Release, x86 — the 3.3.5
client is 32-bit), packages the ready-to-use program
(`Bitfish.exe`, `Bitfish.exe.config` and every DLL it needs,
including `BlackMagic.dll` and `fasmdll_managed.dll`) into one zip,
and gives it back to download. Nothing is compiled on your PC and
Visual Studio is not needed to get a fresh build.

## What is in this change

- `.github/workflows/build-bitfish.yml` — the workflow. It replaces
  the first, simpler version created in the web editor: the package
  is now the **Bitfish-package** artifact the README already
  promises, with the complete ready-to-run folder inside.
- `ACTIONS-BUILD.md` — this file (the README already links to it).

## Option 1: build and download (artifact)

1. On GitHub, open the repository > **Actions** tab >
   **Build Bitfish** > **Run workflow**.
2. Leave the **tag** field empty and press **Run workflow**.
3. Wait for the run to finish green, open it and download the
   **Bitfish-package** artifact at the bottom of the run page.
   Inside it is `Bitfish-<date>-<commit>.zip` plus a
   `.sha256.txt` checksum file.
4. Extract the `Bitfish` folder anywhere, start WoW, enter the
   world, then run `Bitfish.exe`.

The artifact is kept for **30 days**, then GitHub deletes it.
Downloading an artifact requires being logged in to GitHub
(a free account is enough), even in a public repository.

## Option 2: publish a Release

Either:

- Run the workflow manually and fill in the **tag** field, for
  example `v1.2.0`; or
- Push a version tag such as `v1.2.0` to the repository.

The tag is **only the version**, exactly like `v1.2.0`: the letter
`v`, numbers and dots, with no product name and no spaces.
`Bitfish v1.2.0` is invalid — the run stops in the first seconds
and says so, before compiling anything. The product name goes in
the release title, which the workflow fills in as `Bitfish v1.2.0`
for you.

The build then also creates a GitHub **Release** with that tag and
attaches `Bitfish-<tag>.zip` (plus its checksum), so anyone can
download the ready-made program from the repository's **Releases**
page — no GitHub login needed for release downloads. Running it
again with the same tag replaces the release assets instead of
failing. Note this also makes that tag the "latest release" the
in-app update check compares against, so only tag versions you
really want to publish. The tag version is stamped into the
program during the build, so a `v1.2.0` download knows it is
version 1.2.0 and does not offer itself as an update.

Normal pushes to `main` never start this build.

## What the workflow does, step by step

1. Validates the tag first (empty, or exactly like `v1.2.0`), so a
   bad tag fails in seconds instead of after a full build.
2. Checks out the repository on a Windows runner and, on a tagged
   build, stamps the tag version into the program.
3. Restores the NuGet packages (`nuget restore Bitfish.sln`) —
   Bitfish is an old-style project with `packages.config`, so this
   fills the `packages/` folder the references point to.
4. Builds `Bitfish.csproj` in Release with MSBuild.
5. Verifies `bin/Release/Bitfish.exe` exists, is not empty and, on
   a tagged build, carries the tag version; lists the build
   output in the run log.
6. Copies the build output into a staging `Bitfish` folder,
   excluding `*.pdb` debug symbols, logs and `fish-config.json`
   (your saved settings are never shipped). If
   `Bitfish.exe.config` is missing from the output, it is copied
   from `App/App.config`. `README.md` and `LICENSE` are included.
7. Verifies the package is complete: `Bitfish.exe`,
   `Bitfish.exe.config`, `BlackMagic.dll`, `fasmdll_managed.dll`
   and `System.Text.Json.dll`. If anything is missing, the run
   fails and says what.
8. Zips the folder, computes its SHA256, and uploads it as the
   **Bitfish-package** artifact.
9. Only when a tag was given: a second job (the only one with
   write permission) downloads that artifact and creates/updates
   the GitHub Release with the zip attached.

## Honest limits

- **It is not proven until a run finishes green and the downloaded
  package is tested on Windows** (open Bitfish, log in to WoW,
  fish a few casts, close WoW and confirm it stops). The workflow
  was written and checked locally; only a real run proves it.
- This builds the repository **as published on GitHub**. Local
  changes that were never pushed are not included.
- The program still needs .NET Framework 4.7.2 on the user's
  Windows, same as building locally.
- If you do not want to keep this, delete
  `.github/workflows/build-bitfish.yml` and this file; nothing
  else changes. Existing releases stay until deleted manually.
