/**
 * Kopernicus Planetary System Modifier
 * -------------------------------------------------------------
 * This library is free software; you can redistribute it and/or
 * modify it under the terms of the GNU Lesser General Public
 * License as published by the Free Software Foundation; either
 * version 3 of the License, or (at your option) any later version.
 *
 * This library is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the GNU
 * Lesser General Public License for more details.
 *
 * You should have received a copy of the GNU Lesser General Public
 * License along with this library; if not, write to the Free Software
 * Foundation, Inc., 51 Franklin Street, Fifth Floor, Boston,
 * MA 02110-1301  USA
 *
 * This library is intended to be used as a plugin for Kerbal Space Program
 * which is copyright of TakeTwo Interactive. Your usage of Kerbal Space Program
 * itself is governed by the terms of its EULA, not the license above.
 *
 * https://kerbalspaceprogram.com
 */

using HarmonyLib;
using Kopernicus.Components;
using Kopernicus.ConfigParser;
using Kopernicus.Configuration;
using Kopernicus.Configuration.MaterialLoader;
using Kopernicus.Configuration.Parsing;
using Kopernicus.Constants;
using Kopernicus.OnDemand;
using KSPTextureLoader;
using SentinelMission;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using UnityEngine;
#if UNITY_6_7
using PhysicMaterial = UnityEngine.PhysicsMaterial;
using PhysicMaterialCombine = UnityEngine.PhysicsMaterialCombine;
#endif

namespace Kopernicus
{
    // Hook the PSystemSpawn (creation of the planetary system) event in the KSP initialization lifecycle
    [KSPAddon(KSPAddon.Startup.PSystemSpawn, false)]
    public class Injector : MonoBehaviour
    {
        // Name of the config node group which manages Kopernicus
        internal const String ROOT_NODE_NAME = "Kopernicus";

        // The checksum of the System.cfg file.
        [SuppressMessage("ReSharper", "UnusedMember.Local")]
        private const String CONFIG_CHECKSUM = "cc7bda69901a41a4231c0a84696615029c4116834e0fceda70cc18d863279533";

        // Backup of the old system prefab, in case someone deletes planet templates we need at Runtime (Kittopia)
        public static PSystem StockSystemPrefab { get; private set; }

        // Whether the injector is currently patching the prefab
        public static Boolean IsInPrefab { get; private set; }

        public static MapSO moho_height;

        // Awake() is the first function called in the lifecycle of a Unity3D MonoBehaviour.  In the case of KSP,
        // it happens to be called right before the game's PSystem is instantiated from PSystemManager.Instance.systemPrefab
        public void Awake()
        {
            // Abort, if KSP isn't compatible
            if (!CompatibilityChecker.IsCompatible())
            {
                String supported = CompatibilityChecker.VERSION_MAJOR + "." + CompatibilityChecker.VERSION_MINOR + "." +
                                   CompatibilityChecker.REVISION;
                String current = Versioning.version_major + "." + Versioning.version_minor + "." + Versioning.Revision;
                Debug.LogWarning("[Kopernicus] Detected incompatible install.\nCurrent version of KSP: " + current +
                                 ".\nSupported version of KSP: " + supported +
                                 ".\nPlease wait, until Kopernicus gets updated to match your version of KSP.");
                Debug.Log("[Kopernicus] Aborting...");

                // Abort
                Destroy(this);
                return;
            }
            // Log the current version to the log
            String kopernicusVersion = CompatibilityChecker.VERSION_MAJOR + "." +
                                       CompatibilityChecker.VERSION_MINOR + "." + CompatibilityChecker.REVISION +
                                       "-" + CompatibilityChecker.KOPERNICUS;
            String kspVersion = Versioning.version_major + "." + Versioning.version_minor + "." +
                                Versioning.Revision;
            Debug.Log("[Kopernicus] Running Kopernicus " + kopernicusVersion + " on KSP " + kspVersion);
            //Harmony stuff

            Harmony harmony = new Harmony("Kopernicus");
            ApplyHarmonyPatches(harmony);

            // Wrap this in a try - catch block so we can display a warning if Kopernicus fails to load for some reason
            try
            {
                // We're ALIVE
                IsInPrefab = true;
                Logger.Default.SetAsActive();
                Logger.Default.Log("Injector.Awake(): Begin");

                // Parser Config
                ParserOptions.Register("Kopernicus",
                    new ParserOptions.Data
                    {
                        ErrorCallback = e => Logger.Active.LogException(e),
                        LogCallback = s => Logger.Active.Log(s)
                    });

                // Yo garbage collector - we have work to do man
                DontDestroyOnLoad(this);

                // If the planetary manager does not work, well, error out
                if (PSystemManager.Instance == null)
                {
                    // Log the error
                    Logger.Default.Log("Injector.Awake(): If PSystemManager.Instance is null, there is nothing to do");
                    DisplayWarning();
                    return;
                }

                if (RuntimeUtility.RuntimeUtility.KopernicusConfig.UseStockMohoTemplate)
                {
                    moho_height =
                        Utility.FindBody(PSystemManager.Instance.systemPrefab.rootBody, "Moho")
                            ?.pqsVersion?.GetComponentInChildren<PQSMod_VertexHeightMap>()?.heightMap;
                }

                // Was the system template modified?
#if !DEBUG
                String systemCfgPath = KSPUtil.ApplicationRootPath + "GameData/Kopernicus/Config/System.cfg";
                if (File.Exists(systemCfgPath))
                {
                    Byte[] data = File.ReadAllBytes(systemCfgPath);
                    using (SHA256 sha256 = SHA256.Create())
                    {
                        String checksum = BitConverter.ToString(sha256.ComputeHash(data));
                        checksum = checksum.Replace("-", "");
                        checksum = checksum.ToLower();
                        if (checksum != CONFIG_CHECKSUM)
                        {
                            throw new Exception(
                                "The file 'Kopernicus/Config/System.cfg' was modified directly without ModuleManager");
                        }
                    }
                }
#endif

                // Find all material loaders
                MaterialLoader.BuildRegistry();

                // Backup the old prefab
                StockSystemPrefab = PSystemManager.Instance.systemPrefab;

                // Patch the stock templates before any configs get applied to them
                PrePatchFixups();

                // Fire Pre-Load Event
                Events.OnPreLoad.Fire();

                // Load mesh hashes for cache validation
                RuntimeUtility.MeshHashManager.LoadHashes();

                // Get the current time
                DateTime start = DateTime.Now;

                // Get the configNode
                ConfigNode kopernicus = GameDatabase.Instance.GetConfigs(ROOT_NODE_NAME)[0].config;

                // THIS IS WHERE THE MAGIC HAPPENS - OVERWRITE THE SYSTEM PREFAB SO KSP ACCEPTS OUR CUSTOM SOLAR SYSTEM AS IF IT WERE FROM SQUAD
                PSystemManager.Instance.systemPrefab =
                    Parser.CreateObjectFromConfigNode<Loader>(kopernicus, "Kopernicus").SystemPrefab;

                // Clear space center instance so it will accept nouveau Kerbin
                SpaceCenter.Instance = null;

                // Add a handler so that we can do post spawn fixups.
                PSystemManager.Instance.OnPSystemReady.Add(PostSpawnFixups);

                // RuntimeUtility will do the same once it spawns, but that doesn't happen until
                // the MainMenu scene, we do it here until that happens.
                Events.OnMapSOLoad.Add(ActivateOnDemandStorage);

                // Save mesh hashes after all bodies are loaded
                RuntimeUtility.MeshHashManager.SaveHashes();

                // Fire Post-Load Event
                Events.OnPostLoad.Fire(PSystemManager.Instance.systemPrefab);

                // Done executing the awake function
                TimeSpan duration = DateTime.Now - start;
                Logger.Default.Log("Injector.Awake(): Completed in: " + duration.TotalMilliseconds + " ms");
                Logger.Default.Flush();
                IsInPrefab = false;
            }
            catch (Exception e)
            {
                // Log the exception
                Debug.LogException(e);

                // Open the Warning popup
                DisplayWarning();
            }
            finally
            {
                // Drop the preloaded biome maps that didn't get used.
                BiomeMapPreloader.ClearCache();

                // Attempt to reduce memory usage by immediately unloading unused textures
                TextureLoader.ImmediatelyDestroyUnusedTextures();
            }
        }

        // Activates each Harmony patch class individually. A patch class that isn't listed here is never applied.
        private static void ApplyHarmonyPatches(Harmony harmony)
        {
            // Kopernicus.Patches
            harmony.CreateClassProcessor(typeof(Patches.CelestialBody_CBUpdate)).Patch();
            harmony.CreateClassProcessor(typeof(Patches.CelestialBody_Start)).Patch();
            harmony.CreateClassProcessor(typeof(Patches.GameSettings_WriteCfg)).Patch();
#if !KSP_RETOOLED
            harmony.CreateClassProcessor(typeof(Patches.MapSOPatch_Double)).Patch();
            harmony.CreateClassProcessor(typeof(Patches.MapSOPPatch_Float)).Patch();
            harmony.CreateClassProcessor(typeof(Patches.PQS_ResetAndWait)).Patch();
            harmony.CreateClassProcessor(typeof(Patches.PQS_ResetAndWait_MoveNext)).Patch();

            // A home world that orbits a planet. Stock KSP never got support for it, so this covers 1.12.5 and older.
            if (Patches.BodyHierarchy.GameNeedsPatches)
            {
                harmony.CreateClassProcessor(typeof(Patches.PSystemSetup_SetSpaceCentre)).Patch();
                harmony.CreateClassProcessor(typeof(Patches.Planetarium_FindRootBody)).Patch();
                harmony.CreateClassProcessor(typeof(Patches.HomeWorld_SolarOrbit)).Patch();
                harmony.CreateClassProcessor(typeof(Patches.UIWarpToNextMorning_SolarDay)).Patch();
            }
#endif
            harmony.CreateClassProcessor(typeof(Patches.MapSOPatch_Width)).Patch();
            harmony.CreateClassProcessor(typeof(Patches.MapSOPatch_Height)).Patch();
            harmony.CreateClassProcessor(typeof(Patches.ModuleAsteroid_OnStart)).Patch();
            harmony.CreateClassProcessor(typeof(Patches.ModuleAsteroidInfo_OnStart)).Patch();
            harmony.CreateClassProcessor(typeof(Patches.ModuleCometInfo_OnStart)).Patch();
            harmony.CreateClassProcessor(typeof(Patches.OrbitPhysicsManager_setDominantBody)).Patch();
            harmony.CreateClassProcessor(typeof(Patches.PQS_StartSphere)).Patch();
            harmony.CreateClassProcessor(typeof(Patches.PQS_UpdateQuadsInit)).Patch();
            harmony.CreateClassProcessor(typeof(Patches.PQS_UpdateVisual)).Patch();
            harmony.CreateClassProcessor(typeof(Patches.PQSLandControl_OnVertexBuildHeight)).Patch();
            harmony.CreateClassProcessor(typeof(Patches.ProceduralSpaceObject_Generate)).Patch();
            harmony.CreateClassProcessor(typeof(Patches.PSpaceObject_CreateCollider)).Patch();
            harmony.CreateClassProcessor(typeof(Patches.ROCManager_ValidateCBBiomeCombos)).Patch();
            harmony.CreateClassProcessor(typeof(Patches.SentinelUtilities_FindInnerAndOuterBodies)).Patch();
            harmony.CreateClassProcessor(typeof(Patches.SiteNode_SetupWaypoint)).Patch();
            harmony.CreateClassProcessor(typeof(Patches.SpaceCenterCamera2_Start)).Patch();
            harmony.CreateClassProcessor(typeof(Patches.SpaceObjectCollider_CompositeSolid_BuildCompositeMesh)).Patch();
            harmony.CreateClassProcessor(typeof(Patches.SpaceObjectCollider_LinkChunks)).Patch();
            harmony.CreateClassProcessor(typeof(Patches.SpaceObjectCollider_Setup)).Patch();
            harmony.CreateClassProcessor(typeof(Patches.SpaceObjectCollider_UpdateGenRange)).Patch();

            // Kopernicus
            harmony.CreateClassProcessor(typeof(PQSLandControlFixer)).Patch();

            // Kopernicus.Components.ModularScatter
            harmony.CreateClassProcessor(typeof(Components.ModularScatter.PQSMod_LandClassScatterQuad_OnQuadUpdate)).Patch();
            harmony.CreateClassProcessor(typeof(Components.ModularScatter.PQSMod_LandClassScatterQuad_Destroy)).Patch();
            harmony.CreateClassProcessor(typeof(Components.ModularScatter.PQSLandControl_LandClassScatter_AddScatterMeshController)).Patch();
            harmony.CreateClassProcessor(typeof(Components.ModularScatter.PQSLandControl_LandClassScatter_BuildCache)).Patch();
            harmony.CreateClassProcessor(typeof(Components.ModularScatter.PQSLandControl_LandClassScatter_Setup)).Patch();

            // Kopernicus.RuntimeUtility
            // KSP Retooled sets the floating origin from double-precision positions by itself.
#if !KSP_RETOOLED
            harmony.CreateClassProcessor(typeof(RuntimeUtility.PreciseKSCFloatingOrigin)).Patch();
            harmony.CreateClassProcessor(typeof(RuntimeUtility.PreciseFlightFloatingOrigin)).Patch();
#endif
        }

        #region PrePatchFixups
        // Fixups applied to the template bodies before main kopernicus patching is run.
        // These changes are behave as if they are part of stock.
        private static void PrePatchFixups()
        {
            StandardizePhysicsMaterial();
        }

        // Stock only gives bodies with an ocean a physics material, the rest
        // use Unity's default (why squad). This makes all planets have the
        // same physics material by default as kerbin.
        private static void StandardizePhysicsMaterial()
        {
            PSystemBody kerbin = Utility.FindBody(StockSystemPrefab.rootBody, "Kerbin");
            PQSMod_QuadMeshColliders kerbinColliders = kerbin?.pqsVersion != null
                ? Utility.GetMod<PQSMod_QuadMeshColliders>(kerbin.pqsVersion)
                : null;

            PhysicMaterial ground = kerbinColliders?.physicsMaterial;
            if (ground == null)
            {
                ground = new PhysicMaterial
                {
                    name = "Ground",
                    dynamicFriction = 0.9f,
                    staticFriction = 0.9f,
                    bounciness = 0.0f,
                    frictionCombine = PhysicMaterialCombine.Maximum,
                    bounceCombine = PhysicMaterialCombine.Minimum
                };
            }

            StandardizePhysicsMaterial(StockSystemPrefab.rootBody, ground);
        }

        private static void StandardizePhysicsMaterial(PSystemBody body, PhysicMaterial ground)
        {
            if (body.pqsVersion != null)
            {
                var colliders = body.pqsVersion.GetComponentsInChildren<PQSMod_QuadMeshColliders>(true);
                foreach (var mod in colliders)
                {
                    if (mod.physicsMaterial.IsNotNullOrDestroyed())
                        continue;

                    mod.physicsMaterial = ground;
                }
            }

            foreach (PSystemBody child in body.children)
                StandardizePhysicsMaterial(child, ground);
        }
        #endregion

        // Post spawn fixups (ewwwww........)
        public void PostSpawnFixups()
        {
            // Wrap this in a try - catch block so we can display a warning if Kopernicus fails to load for some reason
            try
            {
                // Log
                Debug.Log("[Kopernicus]: Post-Spawn");
                // Fire Event
                Events.OnPreFixing.Fire();
                // Fix the SpaceCenter
                try
                {
                    SpaceCenter.Instance = PSystemManager.Instance.localBodies.First(cb => cb.name.Equals(RuntimeUtility.RuntimeUtility.KopernicusConfig.HomeWorldName)).GetComponentsInChildren<SpaceCenter>(true).FirstOrDefault();
                    CelestialBody hb = FlightGlobals.GetBodyByName(RuntimeUtility.RuntimeUtility.KopernicusConfig.HomeWorldName);
                    PSystemSetup.Instance.pqsToActivate = RuntimeUtility.RuntimeUtility.KopernicusConfig.HomeWorldName;
                    Planetarium.fetch.Home = hb;
                    foreach (PSystemSetup.SpaceCenterFacility sc in PSystemSetup.Instance.SpaceCenterFacilities)
                    {
                        sc.pqsName = RuntimeUtility.RuntimeUtility.KopernicusConfig.HomeWorldName;
                        sc.hostBody = hb;
                    }
                    foreach (LaunchSite lc in PSystemSetup.Instance.LaunchSites)
                    {
                        lc.pqsName = RuntimeUtility.RuntimeUtility.KopernicusConfig.HomeWorldName;
                    }
                }
                catch
                {
                    SpaceCenter.Instance = PSystemManager.Instance.localBodies.First(cb => cb.isHomeWorld).GetComponentsInChildren<SpaceCenter>(true).FirstOrDefault();
                }
                //Fix space center camera assignments
                if (SpaceCenter.Instance != null)
                {
                    SpaceCenter.Instance.Start();
                }
                // Fix the flight globals index of each body and patch it's SOI
                Int32 counter = 0;
                CelestialBody mockBody = null;
                foreach (CelestialBody body in FlightGlobals.Bodies)
                {
                    //Find ye old watchdog for slaying (if it exists)
                    if (body.name.Equals("KopernicusWatchdog"))
                    {
                        mockBody = body;
                    }
                    // Event
                    Events.OnPreBodyFixing.Fire(body);

                    // Patch the flightGlobalsIndex
                    body.flightGlobalsIndex = counter++;

                    // Finalize the Orbit
                    if (body.Get("finalizeBody", false))
                    {
                        OrbitLoader.FinalizeOrbit(body);
                    }

                    // Set Custom OrbitalPeriod
                    if (body.Has("customOrbitalPeriod"))
                    {
                        OrbitLoader.OrbitalPeriod(body);
                    }

                    // Patch the SOI
                    if (body.Has("sphereOfInfluence"))
                    {
                        body.sphereOfInfluence = body.Get<Double>("sphereOfInfluence");
                    }

                    // Patch the Hill Sphere
                    if (body.Has("hillSphere"))
                    {
                        body.hillSphere = body.Get<Double>("hillSphere");
                    }

                    // Make the Body a barycenter
                    if (body.Get("barycenter", false))
                    {
                        foreach (Collider collider in body.scaledBody.GetComponentsInChildren<Collider>(true))
                        {
                            collider.enabled = false;
                        }
                        body.scaledBody.SetActive(false);
                    }

                    // Make the bodies scaled space invisible 
                    if (body.Get("invisibleScaledSpace", false))
                    {
                        foreach (Renderer renderer in body.scaledBody.GetComponentsInChildren<Renderer>(true))
                        {
                            renderer.enabled = false;
                        }

                        foreach (Collider collider in body.scaledBody.GetComponentsInChildren<Collider>(true))
                        {
                            collider.enabled = false;
                        }

                        foreach (ScaledSpaceFader fader in body.scaledBody.GetComponentsInChildren<ScaledSpaceFader>(
                            true))
                        {
                            fader.enabled = false;
                        }
                    }
                    else
                    {
                        foreach (Renderer renderer in body.scaledBody.GetComponentsInChildren<Renderer>(true))
                        {
                            if (renderer.enabled)
                            {
                                foreach (Collider collider in body.scaledBody.GetComponentsInChildren<Collider>(true))
                                {
                                    collider.enabled = true;
                                }
                            }
                        }
                    }
                    if ((!body.isStar) && (RuntimeUtility.RuntimeUtility.KopernicusConfig.UseRealWorldDensity))
                    {
                        if ((!Utility.IsStockBody(body)) && (RuntimeUtility.RuntimeUtility.KopernicusConfig.LimitRWDensityToStockBodies))
                        {
                            //Do Nothing
                        }
                        else
                        {
                            float realWorldSize = RuntimeUtility.RuntimeUtility.KopernicusConfig.RealWorldSizeFactor;
                            float rescaleFactor = RuntimeUtility.RuntimeUtility.KopernicusConfig.RescaleFactor;
                            float gpm;
                            if (!body.hasSolidSurface && !body.isStar) //This catches Joolian-template gas giants and applies a better mass template to them.
                            {
                                if (RuntimeUtility.RuntimeUtility.KopernicusConfig.UseOlderRWScalingLogic)
                                {
                                    gpm = (rescaleFactor / realWorldSize) * 2.5f;
                                }
                                else
                                {
                                    body.Mass = Utility.GasGiantMassFromRadius(body.Radius);
                                    Double rsq = body.Radius;
                                    rsq *= rsq;
                                    body.GeeASL = body.Mass * (6.67408E-11 / 9.80665) / rsq;
                                    body.gMagnitudeAtCenter = body.GeeASL * 9.80665 * rsq;
                                    body.gravParameter = body.gMagnitudeAtCenter;
                                    gpm = 1f;
                                }
                            }
                            else
                            {
                                gpm = rescaleFactor / realWorldSize;
                            }
                            if (gpm < 0.99f || gpm > 1.01f)
                            {
                                body.GeeASL *= gpm;
                                body.scienceValues.spaceAltitudeThreshold *= gpm;
                                if (!RuntimeUtility.RuntimeUtility.KopernicusConfig.UseOlderRWScalingLogic)
                                {
                                    body.gravParameter = body.GeeASL * 9.81 * (body.Radius * body.Radius);
                                }
                                else
                                {
                                    body.gravParameter *= gpm;
                                }
                            }
                        }
                    }
                    // Event
                    Events.OnPostBodyFixing.Fire(body);

                    // Log
                    Logger.Default.Log("Found Body: " + body.bodyName + ":" + body.flightGlobalsIndex + " -> SOI = " +
                                       body.sphereOfInfluence + ", Hill Sphere = " + body.hillSphere);
                }
                //Mark the watchdog for proper removal
                if (mockBody != null)
                {
                    try
                    {
                        FlightGlobals.Bodies.Remove(mockBody);
                        if (Kopernicus.Components.KopernicusStar.GetLocalStar(mockBody).orbitingBodies.Contains(mockBody))
                        {
                            Kopernicus.Components.KopernicusStar.GetLocalStar(mockBody).orbitingBodies.Remove(mockBody);
                        }
                        mockBody.gameObject.DestroyGameObject();
                    }
                    catch
                    {

                    }
                }

                // Fix the maximum viewing distance of the map view camera (get the farthest away something can be from the root object)
                PSystemBody rootBody = PSystemManager.Instance.systemPrefab.rootBody;
                Double maximumDistance = 1000d;
                if (rootBody != null)
                {
                    maximumDistance = rootBody.celestialBody.Radius * 100d;
                    if (rootBody.children != null && rootBody.children.Count > 0)
                    {
                        foreach (PSystemBody body in rootBody.children)
                        {
                            if (body.orbitDriver != null)
                            {
                                maximumDistance = Math.Max(maximumDistance,
                                    body.orbitDriver.orbit.semiMajorAxis * (1d + body.orbitDriver.orbit.eccentricity));
                            }
                            else
                            {
                                Debug.Log("[Kopernicus]: Body " + body.name + " has no Orbit driver!");
                            }
                        }
                    }
                    else
                    {
                        Debug.Log("[Kopernicus]: Root body children null or 0");
                    }
                }
                else
                {
                    Debug.Log("[Kopernicus]: Root body null!");
                }

                if (Templates.MaxViewDistance >= 0)
                {
                    maximumDistance = Templates.MaxViewDistance;
                    Debug.Log("Found max distance override " + maximumDistance);
                }
                else
                {
                    Debug.Log("Found max distance " + maximumDistance);
                }

                PlanetariumCamera.fetch.maxDistance =
                    (Single)maximumDistance * 3.0f / ScaledSpace.Instance.scaleFactor;

                // Call the event
                Events.OnPostFixing.Fire();

                // Flush the logger
                Logger.Default.Flush();

                // Fixups complete, time to surrender to fate
                Destroy(this);
            }
            catch (Exception e)
            {
                // Log the exception
                Debug.LogException(e);

                // Open the Warning popup
                DisplayWarning();
            }
        }

        // Displays a warning if Kopernicus failed to load for some reason
        public static void DisplayWarning()
        {
            PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), "KopernicusFail", "Warning",
                "Kopernicus was not able to load the custom planetary system due to an exception in the loading process.\n" +
                "Loading your saved game is NOT recommended, because the missing planets could corrupt it and delete your progress.\n\n" +
                "Please contact the planet pack author or the Kopernicus team about the issue and send them a valid bug report, including your KSP.log, your ModuleManager.ConfigCache file and the folder Logs/Kopernicus/ from your KSP root directory.\n\n",
                "OK", true, UISkinManager.GetSkin("MainMenuSkin"));
        }


        void ActivateOnDemandStorage(ILoadOnDemand map) =>
            OnDemandStorage.ActivateMap(map);

        // Log the destruction of the injector
        public void OnDestroy()
        {
            PSystemManager.Instance.OnPSystemReady.Remove(PostSpawnFixups);
            Events.OnMapSOLoad.Remove(ActivateOnDemandStorage);
            Logger.Default.Log("Injector.OnDestroy(): Complete");
            Logger.Default.Flush();
        }
    }
}
