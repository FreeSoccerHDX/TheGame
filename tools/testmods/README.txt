Example mods for the mod manager tests (roadmap stage 44). Not loaded by the game: the Core tests
(tools/CoreTests/ModManagerTests.cs) and the tour step "modmanager" add this folder as extra mods.
To try them in the game, copy a folder into the user mods folder ("Mod-Ordner öffnen").
0.49: ../testmods_scripts/script_runaway shows a script that is switched off by the sandbox (tour step "scripts").

  chain_base      test.chain.base 1.2.0   adds item.test_gear
  chain_addon     test.chain.addon 1.0.0  needs test.chain.base ^1.2, loads after example; adds item.test_widget + recipe
  conflict_rival  test.rival 0.3.0        conflicts with test.chain.base
  broken_json     mod.json is not valid JSON (line 4)
  broken_data     test.broken.data 0.1.0  valid manifest, data with a missing name and an unknown item
