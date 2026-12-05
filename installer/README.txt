MSE Civil 3D Tools - tools for designing MSE (reinforced soil) retaining walls
==============================================================================

A plugin for Autodesk Civil 3D 2024, 2025 and 2026. It adds its own ribbon tab
"MSE Wall" and these commands:

  Facing                MSE_Facing<Action>: create, by profile, edit, rebuild,
                        rotate, mode, gaps, replace block, projections, tables;
                        diagnostics
  Corridor editing      link a profile view to a corridor, link editor, break,
                        ELEVATION CHANGE (the profile and corridor are split into
                        two baselines); diagnostics
  Corridor sections     place sections on the profile, edit marks; diagnostics
  on profile
  Corridor              polylines from the corridor
  Schedules and         wall materials schedule, geometric properties
  properties
  General               PTP - the transparent "point by profile" command
                        (works while another command is running); diagnostics

  The remaining commands (corridor surfaces, subassembly renaming, splitting by
  profile, steps, cleanup after export, wall polylines) are not on the ribbon;
  they are available from the command line.

REQUIREMENTS
  Autodesk Civil 3D 2024, 2025 or 2026 (not plain AutoCAD: it uses Civil 3D
  alignments, profiles and corridors). Windows 10/11, 64-bit.

INSTALLATION (single user, no administrator rights needed)
  1. Extract the archive to any folder.
  2. Close Civil 3D and run Install.cmd (double-click).
  3. Start Civil 3D. The "MSE Wall" ribbon tab appears.
     If the tab is missing, type MSE_RIBBON on the command line.

  The installer also sets up the wall SUBASSEMBLIES (Civil 3D 2024 only) for
  every language of Civil 3D on the computer:
     C:\ProgramData\Autodesk\C3D 2024\<language>\Imported Tools\
         ReinforcementSoilRetainWalls
  The assembly is the same everywhere: its parameter names, codes and messages
  follow the language of the running Civil 3D. The catalog and the tool palette
  are per language: "Стены MSE" in Russian Civil 3D, "MSE Walls" in the others.
  A palette is added only for a language that has been started at least once;
  otherwise start it and run Install.cmd again. If access to ProgramData is
  denied, run Install.cmd as administrator.

  Manually: copy the MSE_Civil3D_Tools.bundle folder to
     %APPDATA%\Autodesk\ApplicationPlugins
  NETLOAD is not needed: Civil 3D loads the bundle by itself at startup.

UPDATING
  Close Civil 3D and run Install.cmd of the new version: the old one is replaced.

UNINSTALLING
  Uninstall.cmd (or delete the bundle folder). Data in drawings (markers, links,
  facing) stays: without the plugin it is simply not processed. The subassembly
  palette is removed, the subassemblies themselves stay in ProgramData: corridors
  in drawings refer to them.

IF SOMETHING DOES NOT WORK
  * Install.cmd says "bundle not found": it lists the folders it searched.
    The installation log is %TEMP%\MSE_Install.log. If the archive does not
    open or extracts incompletely, it is damaged - download it again.
  * No tab: MSE_RIBBON.
  * "Unknown command": the plugin is not loaded. Check that the bundle is in
    %APPDATA%\Autodesk\ApplicationPlugins and that Civil 3D is 2024-2026.
  * Civil 3D asks whether to trust the assembly (SECURELOAD): the
    ApplicationPlugins folder is trusted by default; for another folder add it
    to TRUSTEDPATHS.
  * A crash or odd behavior when working with corridor breaks: send the file
    %APPDATA%\MSE\BreakTrace.log - its last line shows the step where it stopped.

LICENSE AND SOURCES
  MIT. https://github.com/monovSi-create/Civil3D_ForRfRW
