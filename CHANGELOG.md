# Kopernicus Changelog

## 257
1. Fixed "Return to KSC" waypoint being mistakenly misplaced if the homeworld was not named "Kerbin"
2. Fixed KSPTL textures not properly setting texture options.
3. Fix rotation periods for CBs with >90deg inclination.
4. Skip the precise floating origin patches on Retooled 1.13.0, which patches them itself.
5. Performance improvements to png biome map loading (async loading).

## 256
1. Changed main menu planet rotation speed to default to Kerbin speed and then be only configurable by author via mainMenuBodyRotationMult parameter, because it turns out some planet pack worlds (Mesbin etc) actually spin dangerously fast.
2. If you are a user with epilepsy please download this immediately.

## 255
1. This is a big one:  PostSpawnOrbit is hereby deprecated, as the homeworld can now NATIVELY BE PLACED ON A MOON WITHOUT BUGS.
2. Changed main menu planet rotation speed to not be inverse to its true rotation period (which could produce truly disturbingly fast planet rotators).
3. Added body parameter "mainMenuBodyRotationMult" which is a multiplier for body main menu rotation speed, if desired.
4. Some other small bugfixes, nothing too major, if interested consult gitlog.

## 254
1. Added support for...  a mysterious something.  What could it be?

## 253
1. Fixed a bug in Kopernicus that could wreck games for Principia/RSS players.  If you arne't using those mods, you are fine.  If you are, you are urged to upgrade.

## 252
1. Removed Kopernicus KSCScatterMask option since the main offending mod (Parallax) has fixed support for their own version that just works.
2. You can now reassign a bodies flightGlobalsIndex using parameter "requestedFlightGlobalsIndex".  It will then be assigned if possible on the body.  See wiki.
3. Fixed a scenario where a config would fail to be written under some circumstances. Fix by @sarbian.  Closes issue #948.
4. Scaled space meshes for bodies below 489m will will no longer always be black.
5. Minor tweaks for the hot new rewritten Kittopia (check it out!).
6. Rings now support custom materials.
7. All stock bodies now have the same physics material as kerbin (unless squad gave them a non-default one already).
8. Maps that take HeightAlpha will now transparently work with RG16, RGHalf, RGFloat, and BC5.


## 251
1. Hotfix for the KSC masking feature doing a harmless nullref when you did a quicksave.
2. Also reinstated the previously removed "buggy code" after rewriting it to not be buggy anymore (the code helps stability with real large distance systems, like multistar setups).

## 250
1. Hotfix for the KSC masking feature clobbering some PQS features it shouldn't in certain mods (Kerbal Wilds, etc).
2. Also improved PQS borders in rescale situations by removing some old buggy code.

## 249
1. Added a Kopernicus KSC scatter cleanup feature.  Works great with the stock KSC.  Off by default, it can be enabled by Kopernicus_Config.cfg option CleanupKSCScatters, also found in the GUI.  Needs a scene switch to take effect.
2. This uses a mask file found in the graphics folder, and a configuration found in the config folder, in case you are looking to use a customized KSC.  That will need help from you.  Its a simple black and white .dds mask file.  Normal KSC's need not apply.

## 248
1. Asteroid groups can now set the physical radius of each size class directly, in meters, via a `ClassRadius` node.
   Classes left out of the node keep the stock scaling.
2. Asteroid groups can now set `minClass`/`maxClass` to restrict which size classes they generate.
   Defaults (A and I) preserve existing behaviour; note that stock's own spawner only goes up to E.
3. Fixed a `Size` curve that evaluates to exactly 1 producing an out-of-range size class, which
   resolved to a nonexistent `Procedural/PA_9` prefab and left the object with no model or mass.
4. Improved solar panel allocation performance in multistar situations.
5. Implemented a partial for for github issue #825, "Strange behavior with fast rotators"
6. Fix some shader deactivation issues at altitude on Bop.
7. Add German Localization.

## 247
1. Added a series of fallback implementations to prevent old mods from not working with the new material loaders (this means if your mod didn't work with 244 forward, it should now).
2  Fixed NRE spam with black holes lacking a sclaedbody.  Needs testing.
3. Reworked PQSMod_OnDemandHandler to better handle when maps and textures should be unloaded.

## 246
1. Hotfixed a material loader regression that caused issues with MPE and other mods.

## 245
1. Fixed a bug where custom oceans were not assigned to the right layer, causing them to 
   glow orange during reentry.
2. Fixed a bug where a body `identifier` with more than one `/` would be truncated to
   only the first two segements of the identifier.
3. Remove NRE spam when a star does not have a LightEmitter component (singularity, etc)
4. Add proper cache invalidation for scaled space meshes
5. A lot of new features.  See associated blog post:  https://kopernicuswiki.org/RelNotes/release-245.html

## 244
1. Restore NativeByteArray class, because some major mods still use it (RSS).

## 243
1. Kopernicus_config.cfg settings are now done properly in ModuleManager style & syntax.  Old configs will be imported.
2. Reenable a floating origin patch (basically a distant universe stabilization workaround) after a burstPQS change meant it was no longer in conflict with that mod.
3. Improve transpiler performance and logging with custom Assembly-CSharp bundles (mostly useful for debugging).
4. The "missing textures" warning that pops up on broken texture paths in a mod has been reworded slightly to indictate that it may sometimes be a planet pack issue, and not neccasrily the installers fault (though it still can be your fault, obviously, I believe in you!).

## 242
1. Worked around a floating point hack that was interfering with burstPQS (resulting in gemoetric looking terrain in flight), now they play nicely.
2. A handful of tweaks to OnDemand, allowing it to swap textures in/out more efficiently.
3. We now use a CI to make releases.  It should be fine! (Pray for our automated souls, just in case).
4. We now have a nice new error popup when textures don't exist.

## 241
1. Hotfixed a bug where using a BUILTIN/ texture path once could render it unusable in the future.  
   This was aparently introduced in r239.

## 240
1. Fixed a bug where all planet textures were being loaded as greyscale textures.
2. Fixed a number of other small bugs in `KopernicusMapSO`.
3. Fixed a bug where the homeworldname would not reset when uninstalling mods.
4. Changed default Koperncius_Config.cfg setting for UseOnDemandLoader to True. This 
   means new installs will have that set by default.  We aren't changing the setting 
   in existing installs yet, but may in the future as a one-time change as it really
   performs much better now (no real stutter to speak of). Consider switching to it, 
   it saves a good chunk of ram!

## 239
1. Kopernicus no longer errors when texture paths are left blank in configs.
   Instead we now use a default texture - either black or pink depending on map depth.
2. MapSODemand now memory maps dds textures by default, and otherwise reuses the memory
   of textures loaded from asset bundles. This should (hopefully) visibly reduce memory
   usage.
3. Fixed a bug where reading `MapSODemand.Width`/`Height` would return 0 before the
   first time a MapSODemand is loaded, causing `VertexHeightMitchellNetravali` to return
   NaN and therefore causing crashes with principia.
4. Fixed a bug where kopernicus was occasionally causing the next scene to be loaded
   one frame too soon, completely breaking KSPs UI.

## 238
1. Revert PR #760 as well since it was also causing inflated memory usage.

## 237
1. Revert PR #766 since it was causing inflated memory usage.

## 236
1. Minor improvements to load time and memory usage (#754, #748).
2. Improve tracking of solar panel state (#759 by @aebestach).
3. Make supported MapSO features consistent no matter whether on-demand storage
   is enabled (#760).

## 235
1. Major performance improvments in loading time and elsewhere courtesy of KSPTextureLoader.
2. Fixed broken asteroid density rescaling facilities for stock and Kopernicus generator.
3. R16 height maps are now natively supported by `MapSODemand`.

## 234
To see the changelog for previous versions you will need to look at the relevant github release.
