# OSYSWorkbench

OSYSWorkbench is a Windows desktop app for building the projects that changed in a local Git repository. It does not replace Pars. Pars stays a separate command-line tool.

On first launch, choose the folder where your repositories already live, for example `C:\Users\asus\source\repos`. OSYSWorkbench lists every Git working tree in that folder and works from those local checkouts. It does not ask for Git usernames, passwords, or tokens, and it does not clone or fetch.

## What it does

- Shows each repository, its branch, the current commit, and the last commit that built successfully.
- Lists commits since that last built commit.
- Finds the C# projects touched by those commits, across every solution in the repository.
- Rebuilds only those projects with MSBuild, in this order: `OSYS.Types.*`, `OSYS.Business.*`, `OSYS.Orchestration.*`, UI projects, then the rest.
- Copies the matching DLLs from the client and server bin folders into `artifacts\<repository>\<branch>\client` and `server`.
- Switches the local branch from the branch menu, and follows a checkout made in Visual Studio or another Git tool.
- Saves the current commit only when every affected project builds. A failed build leaves the previous commit in place.

The first build on a branch asks for a start date: `yyyy-MM-dd`, `yyyy-MM-dd HH:mm`, or `yyyy-MM-dd HH:mm:ss`. Later builds continue from the saved commit through `HEAD`.

If Pars already saved checkpoints in `%LOCALAPPDATA%\Pars\checkpoints.json`, OSYSWorkbench reads that file once and copies the commit ids into its own store. It never writes back to Pars.

## Requirements

- Windows
- Git on `PATH`
- Visual Studio 2019/2022 or Build Tools with MSBuild
- The client and server binary folders used by the projects you build

The installed app is self-contained. Building from source needs the .NET 10 SDK.

## Install

Download `OSYSWorkbench-win-Setup.exe` from [Releases](https://github.com/enesdikerdelta/OSYSWorkbench/releases) and run it. The setup adds a Start menu and Desktop shortcut.

Settings and last-built commits stay in `%LOCALAPPDATA%\OSYSWorkbench` and survive updates.

To build a local installer from this repository, run `Install.cmd`.

## Updates

The installed app checks [GitHub Releases](https://github.com/enesdikerdelta/OSYSWorkbench/releases) when it starts. If a newer version exists, the title bar shows **Update to** that version. Click it to download the release and restart. Settings and last-built commits stay in `%LOCALAPPDATA%\OSYSWorkbench`.

Pushing `main` updates the source. A new installer appears on Releases only after a version tag is pushed.

1. Change the app.
2. Set the same new version in `src/OSYSWorkbench.App/OSYSWorkbench.App.csproj` and `Install.cmd`.
3. Commit and push `main`.
4. Tag that commit and push the tag:

```powershell
git tag v1.0.2
git push origin main
git push origin v1.0.2
```

GitHub Actions builds `OSYSWorkbench-win-Setup.exe` and uploads it to that release. The tag `v1.0.0` points at the first empty commit and is not an installer release.

## Settings

- Repositories folder: the directory that contains the local Git working trees.
- Client bin: default `C:\OSYS\Client\Bin`.
- Server bin: default `C:\OSYS\Server\Bin`.
- Artifact folder: default `Desktop\OSYSWorkbench\artifacts`. DLLs are written under `<repository>\<branch>`.
- MSBuild path: optional. Empty means Visual Studio MSBuild is found automatically.
- Default configuration: Debug or Release.
- Branch refresh seconds, and whether to follow branch changes made outside the app.
- Open the artifact folder after a successful build.

Build logs are written under `%LOCALAPPDATA%\OSYSWorkbench\logs`.

## Develop

```powershell
dotnet test .\OSYSWorkbench.slnx -c Release
dotnet build .\src\OSYSWorkbench.App\OSYSWorkbench.App.csproj -c Release
```

## License

Apache License 2.0. See [LICENSE](LICENSE).
