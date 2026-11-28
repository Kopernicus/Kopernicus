using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Kopernicus.Components;
using Kopernicus.ConfigParser;
using Kopernicus.Constants;
using KSPTextureLoader;
using Unity.Burst;
using Unity.Jobs;
using UnityEngine;

namespace Kopernicus.Configuration;

using MapInfo = KopernicusCBAttributeMapSO.MapInfo;

internal class BiomeMapPreloader : MonoBehaviour
{
    sealed class CacheEntry
    {
        public ExceptionDispatchInfo exception;
        public MapInfo info;
    }

    private static readonly Dictionary<string, CacheEntry> cache = [];
    private static int active = 0;

    private readonly List<IDisposable> disposables = [];

    public static void Preload()
    {
        if (!CompatibilityChecker.IsCompatible())
            return;

        var go = new GameObject("Kopernicus.BiomeMapPreloader");
        go.AddComponent<BiomeMapPreloader>();
    }

    public static MapInfo GetCachedInfo(string body)
    {
        if (body is null || !cache.TryGetValue(body, out var entry))
            return null;

        if (entry is null)
            return null;

        entry.exception?.Throw();
        return entry.info;
    }

    public static void ClearCache()
    {
        cache.Clear();
    }

    #region Events
    void Awake()
    {
        cache.Clear();
    }

    IEnumerator Start()
    {
        var configs = GameDatabase.Instance.GetConfigs(Injector.ROOT_NODE_NAME);
        if (configs.Length == 0)
            yield break;

        yield return null;

        var root = configs[0].config;
        var seen = new HashSet<string>();

        foreach (var bodyNode in root.GetNodes(Loader.BODY_NODE_NAME))
        {
            // Mirror Loader: duplicate bodies are skipped, first one wins.
            string name = bodyNode.GetValue("identifier") ?? bodyNode.GetValue("name");
            if (!seen.Add(name ?? ""))
                continue;

            ConfigNode properties = bodyNode.GetNode("Properties");
            if (properties is null)
                continue;

            var enumerable = LoadBodyBiomeMap(name, properties);
            if (enumerable is IDisposable disposable)
                disposables.Add(disposable);

            StartCoroutine(enumerable);
            yield return null;
        }
    }

    void OnDestroy()
    {
        foreach (var item in disposables)
        {
            try
            {
                item?.Dispose();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }
    }
    #endregion

    #region Coroutines
    private IEnumerator LoadBodyBiomeMap(string body, ConfigNode node)
    {
        if (cache.ContainsKey(body))
            yield break;

        var entry = new CacheEntry();
        cache.Add(body, entry);

        var enumerator = LoadBodyBiomeMapImpl(body, node, entry);
        using var _guard2 = enumerator as IDisposable;

        while (true)
        {
            object current = null;

            try
            {
                if (!enumerator.MoveNext())
                    yield break;

                current = enumerator.Current;
            }
            catch (Exception e)
            {
                entry.exception = ExceptionDispatchInfo.Capture(e);
                yield break;
            }

            yield return current;
        }
    }

    private IEnumerator LoadBodyBiomeMapImpl(string body, ConfigNode node, CacheEntry entry)
    {
        using var _guard1 = new ActiveGuard();

        string biomeMap = null;
        if (!node.TryGetValue("biomeMap", ref biomeMap))
            yield break;
        if (string.IsNullOrEmpty(biomeMap) || biomeMap.StartsWith("BUILTIN/"))
            yield break;

        var biomes = node.GetNode("Biomes");
        if (biomes is null || biomes.nodes.Count == 0 || biomes.nodes.Count > 256)
            yield break;

        var attrlist = new List<CBAttributeMapSO.MapAttribute>();
        foreach (ConfigNode biome in biomes.nodes)
            attrlist.Add(Parser.CreateObjectFromConfigNode<BiomeLoader>(biome).Value);

        var attributes = attrlist.ToArray();
        var options = new TextureLoadOptions
        {
            Hint = TextureLoadHint.Asynchronous,
        };
        using var handle = TextureLoader.LoadCPUTexture(biomeMap, options);
        yield return handle;

        var texture = handle.GetTexture();
        while (!IsBurstReady())
            yield return null;

        var info = KopernicusCBAttributeMapSO.ConvertFromCPUTexture(attributes, texture);
        using var _guard2 = new CompleteGuard(info.handle);

        entry.info = info;

        while (!info.handle.IsCompleted)
            yield return null;
    }
    #endregion

    struct ActiveGuard : IDisposable
    {
        public ActiveGuard() => active += 1;
        public void Dispose() => active -= 1;
    }

    struct CompleteGuard(JobHandle handle) : IDisposable
    {
        public void Dispose() => handle.Complete();
    }

    #region KSPBurst
    enum BurstState
    {
        Unknown,
        // KSPBurst isn't installed.
        Absent,
        // KSPBurst is installed and we can read its compiler status.
        Present,
        // KSPBurst is installed but we couldn't find its compiler status.
        Unsupported,
    }

    static BurstState burstState;
    static PropertyInfo burstStatus;

    /// <summary>
    /// KSPBurst blocks the main thread if a job gets scheduled for the first
    /// time before its compiler has finished. Check whether we can schedule
    /// the conversion jobs without that happening.
    /// </summary>
    static bool IsBurstReady()
    {
        if (burstState == BurstState.Unknown)
            burstState = FindBurstStatus();

        switch (burstState)
        {
            case BurstState.Absent:
                return true;
            case BurstState.Present:
                string status = burstStatus.GetValue(null)?.ToString();
                return status is "Completed" or "Error";
            default:
                return false;
        }
    }

    static BurstState FindBurstStatus()
    {
        foreach (var loaded in AssemblyLoader.loadedAssemblies)
        {
            if (loaded.assembly.GetName().Name != "KSPBurst")
                continue;

            try
            {
                burstStatus = loaded.assembly
                    .GetType("KSPBurst.KSPBurst")
                    ?.GetProperty("Status", BindingFlags.Public | BindingFlags.Static);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }

            if (burstStatus is null)
                return BurstState.Absent;

            return BurstState.Present;
        }

        return BurstState.Absent;
    }
    #endregion

}

