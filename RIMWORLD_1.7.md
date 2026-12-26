# v26.2 — RimWorld 1.7: compatibility source preview

## Changes
- Default target: .NET 10 / RimWorld 1.7. Optional explicit installed-game references: Assembly-CSharp, Waylith, UnityStubs. Otherwise pinned Krafs.Rimworld.Ref 1.7.5041.
- Harmony 3.0.0-rc.11 compile-time reference for 1.7; runtime supplied by the Harmony mod. No game or Harmony DLLs are intentionally bundled.
- Preserve the existing RimWorld 1.6 net472 / Harmony 2.3.3 compile-time configuration as a separate output. For 1.6, specify a real 1.6 installation. Runtime Harmony must match the game.
- Explicit PatchAll assembly (Harmony 3 guidance). Do not suppress exceptions from failed core patches: inspect the log before using a save. Window_Demand now explicitly imports RimWorld for GenDate.
- LoadFolders selects root/shared localization and exactly one version folder. The seven 1.7 XML files are identical to the existing 1.6 XML; packageId, DefNames, C# type names and Scribe fields are unchanged. No new economic mechanics.
- UnityEngine API calls retained via 1.7 compatibility stubs; no speculative renderer rewrite.

## Compilation
Requires .NET SDK 10 and NuGet access. Run from repository root:

    dotnet build Source/PrivateProperty.csproj -c Release -p:RimWorldVersion=1.7

Or compile against the actual 1.7 installation:

    dotnet build Source/PrivateProperty.csproj -c Release -p:RimWorldVersion=1.7 -p:RimWorldPath="C:/Games/RimWorld"

The path must contain Assembly-CSharp.dll, Waylith.dll and UnityStubs.dll. Output: 1.7/Assemblies/PrivateProperty.dll.
For 1.6, use an installed 1.6 copy and .NET Framework 4.7.2 targeting pack:

    dotnet build Source/PrivateProperty.csproj -c Release -p:RimWorldVersion=1.6 -p:RimWorldPath="C:/Games/RimWorld16"

Output: 1.6/Assemblies/PrivateProperty.dll.

Do not copy the 1.6 DLL into the 1.7 directory or manually bundle Harmony/game references. A source checkout is not ready to install until built. For 1.7, download the complete PrivateProperty-v26.2-RimWorld-1.7 artifact from a successful Actions run, extract its PrivateProperty folder into Mods, and activate game-appropriate Harmony first. If switching versions locally, retain separate game installations and use the explicit version flag.

## Verification status
All eight Python validators passed locally, including XML parsing, localization, source wiring, independent arithmetic models and version folder isolation. These are not C# compilation or in-game tests.
Local environment lacks .NET SDK and reference assemblies, and cannot reach NuGet. The proposed GitHub Actions workflow compiles against 1.7 reference assemblies and checks that only the mod DLL is produced. The first [GitHub Actions run](https://github.com/oleg200604-lang/PrivateProperty/actions/runs/51942963158) successfully completed static validation, compiled the 1.7 assembly, checked DLL isolation and uploaded the assembly. Subsequent runs also stage an installable 1.7-only mod artifact (with 1.6 metadata removed from the staged copy). Check the latest Actions run before downloading. This does not establish runtime compatibility.

## Required 1.7 game checks (fresh colony, then copy of an existing save)
1. Load with the game-appropriate Harmony version. Check Player.log (now under Logs). Confirm PPInit applies all patches without exceptions or missing-target warnings (Harmony 3 validates injection types more strictly). Verify all core property patches, not merely the startup message.
2. Draw and recolor property zones, expand and delete zones, open all UI windows; mesh/material/Graphics and IMGUI calls use Unity compatibility stubs. Check designator and pawn ledger XML patches actually apply.
3. Save/reload ownership, split and recombine stacks of same and different owners, transfer property, forbid unauthorized use, verify ordinary public stockpiles and doors still work.
4. Test banks, public/private shop pricing, food/apparel/drug shopping, budget/ownership/physical silver conservation and canceled transactions.
5. Test consumption and demand history, recipe jobs, raw supply routing, wholesale, wages and autonomous production.
6. Test external trader catalog discovery and arrival, real buying and selling, canceled trade and vanilla trade dialog, plus modded trader kinds.
7. Test a representative modpack; compatibility with all mods is not claimed.

The existing reflection-based hooks (job givers, stack methods, trade sessions, bill ingredients, incident chances) depend on real game API signatures. Their behavior cannot be validated by Python or XML checks. A successful build alone does not establish that these hooks still execute correctly. Do not use valuable saves before the tests pass.

## References
- RimWorld 1.7 Mod Updates: https://rimworldwiki.com/wiki/Modding_Tutorials/RimWorld_1.7_Mod_Updates
- RimRef .NET 10 discussion: https://github.com/krafs/RimRef/discussions/108
- RimRef package: https://www.nuget.org/packages/Krafs.Rimworld.Ref/1.7.5041
- Harmony package: https://www.nuget.org/packages/Lib.Harmony/3.0.0-rc.11
