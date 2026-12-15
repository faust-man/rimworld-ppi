# Persona Psycast Infusion

## Workshop releases

Commit the updated mod files and DLLs, then push a version tag such as `v1.0.0`. GitHub Actions packages the tagged commit and attaches `rimworld-ppi-v1.0.0.zip` to its GitHub Release.

Download the ZIP and open PowerShell 7 in this repository. For the first SteamCMD login, run `steamcmd.exe +login YOUR_STEAM_LOGIN +quit` from your terminal and complete Steam Guard there. Then publish the ZIP to [Workshop item 3856789558](https://steamcommunity.com/sharedfiles/filedetails/?id=3856789558):

```powershell
./scripts/Workshop.ps1 -Archive ./rimworld-ppi-v1.0.0.zip -SteamUser YOUR_STEAM_LOGIN
```

Add `-WhatIf` to validate the ZIP and print its destination without contacting Steam. Use `-SteamCmd 'C:\SteamCMD\steamcmd.exe'` if SteamCMD is outside your PATH and `-ChangeNote 'Your release notes'` to set the Workshop change note.
