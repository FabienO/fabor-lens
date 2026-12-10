# Publishing

How releases are made, and the two optional steps that need an account or a purchase.

## Making a release

1. Update `Version` in `src/FaborLens/FaborLens.csproj` and add a section to `CHANGELOG.md`.
2. Tag and push:

       git tag v1.0.0
       git push origin v1.0.0

The Release workflow builds the installer and a portable zip, and attaches them to a GitHub release with `SHA256SUMS.txt`.

Every ordinary push also builds the installer without publishing it. It is kept for a week as the `installer-preview` artifact of the Build workflow, which is a handy way to try a build before tagging.

## Code signing (optional, costs money)

Unsigned installers trigger a "Windows protected your PC" warning. Removing it needs a code-signing certificate, which is bought yearly from a certificate authority. The cheapest route that works on GitHub's build machines is a cloud signing service such as Azure Trusted Signing, because modern certificates can no longer be exported as a file.

Once you have one:

1. Add the service's credentials as repository secrets.
2. In `.github/workflows/release.yml`, sign `dist\publish\FaborLens.exe` before the installer is built, then sign `dist\FaborLens-Setup-*.exe` after it. The service's documentation gives the exact step.

Even when signed, a brand-new certificate shows the warning until enough people have installed the app.

## winget (optional, free)

A winget listing lets people run `winget install FabienO.FaborLens`. It needs the repository and at least one release to be public.

1. Install the helper: `winget install wingetcreate`
2. Create the manifest from a release's installer:

       wingetcreate new https://github.com/FabienO/fabor-lens/releases/download/v1.0.0/FaborLens-Setup-1.0.0.exe

   Answer its questions (package identifier `FabienO.FaborLens`; the installer type is Inno, per-user) and let it open a pull request to `microsoft/winget-pkgs`. Microsoft reviews it, usually within a few days.
3. For later versions: `wingetcreate update FabienO.FaborLens --version 1.0.1 --urls <new installer URL> --submit`
