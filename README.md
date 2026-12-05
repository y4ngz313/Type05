# Type-05

Source code for **Type-05**, adding the relentless patrol machine from ROUTINE
by Lunar Software to Lethal Company.

| Creature | Plugin project |
|---|---|
| Type-05 | `src/Y4NGZType05` |

Type-05 registers through DawnLib and places dormant bodies through Y4NGZCore.

## Repository scope

This public repository contains the source tree and an active-project solution.
Compiled DLLs, Thunderstore staging files, runtime asset bundles, private
planning documents, and local deployment output are not included.

## Building

Install the .NET SDK used by the project, Lethal Company, BepInEx 5, DawnLib,
and Y4NGZCore, then build the solution:

```powershell
dotnet build .\Type05.slnx -c Debug
```

The project file uses the standard Steam installation and MSBuild defaults on
Windows. You can override local reference locations with MSBuild properties
such as `GameManagedDir`, `BepInExCore`, and `BepInExPlugins`.

Debug builds compile without deploying. Release builds retain the project's
local deployment behavior and can be redirected with `DeployTarget`.

## Bugs and feedback

Open an issue with the moon and interior, whether the problem occurred for the
host or a client, and the relevant `BepInEx/LogOutput.log` excerpt.
