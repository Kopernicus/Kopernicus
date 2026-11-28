using System;
using System.Threading;
using KSP.UI.Screens.DebugToolbar.Screens.Cheats;
using KSPTextureLoader;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using UnityEngine;
using Kopernicus.Components;
using System.Runtime.InteropServices;

[assembly: RegisterGenericJobType(typeof(KopernicusCBAttributeMapSO.ConvertFromTexture<CPUTexture2D.KopernicusPalette4>))]
[assembly: RegisterGenericJobType(typeof(KopernicusCBAttributeMapSO.ConvertFromTexture<CPUTexture2D.KopernicusPalette8>))]
[assembly: RegisterGenericJobType(typeof(KopernicusCBAttributeMapSO.ConvertFromTexture<CPUTexture2D.RGBA32>))]
[assembly: RegisterGenericJobType(typeof(KopernicusCBAttributeMapSO.ConvertFromTexture<CPUTexture2D.RGB24>))]
[assembly: RegisterGenericJobType(typeof(KopernicusCBAttributeMapSO.ConvertFromTexture<CPUTexture2D.R8>))]

namespace Kopernicus.Components;

[BurstCompile]
public partial class KopernicusCBAttributeMapSO
{
    internal class MapInfo
    {
        public Quantization quantization;
        public MapAttribute[] attributes;
        public int width;
        public int height;
        public byte[] data;
        public JobHandle handle;
        public int badPixelsCount;
    }

    [BurstCompile]
    internal unsafe struct ConvertFromTexture<TTex> : IJobParallelFor
        where TTex : unmanaged, ICPUTexture2D
    {
        public TTex texture;

        [NativeDisableUnsafePtrRestriction]
        public int* badPixelsCount;

        [NativeDisableParallelForRestriction]
        [NativeDisableContainerSafetyRestriction]
        public NativeArray<byte> output;

        [ReadOnly]
        [DeallocateOnJobCompletion]
        public NativeArray<Color32> biomeColors;

        public float nonExactThreshold;

        public void Execute(int y)
        {
            ref int badPixelsCount = ref *this.badPixelsCount;
            int baseIndex = y * texture.Width;

            for (int x = 0; x < texture.Width; ++x)
            {
                int index = baseIndex + x;
                var color = texture.GetPixel32(x, y);

                int biome = -1;
                for (int i = 0; i < biomeColors.Length; ++i)
                {
                    if (!RGBEquals(biomeColors[i], color))
                        continue;

                    biome = i;
                    break;
                }

                if (biome == -1)
                {
                    Interlocked.Increment(ref badPixelsCount);

                    // Neighbour coordinates match GetBilinearCoordinates: x wraps, y clamps.
                    int x1 = x + 1 == texture.Width ? 0 : x + 1;
                    int y1 = y + 1 == texture.Height ? y : y + 1;

                    biome = GetStockBiomeIndex(
                        biomeColors,
                        color,
                        texture.GetPixel32(x1, y),
                        texture.GetPixel32(x, y1),
                        texture.GetPixel32(x1, y1),
                        GetIntNonExactThreshold(nonExactThreshold)
                    );
                }

                output[baseIndex + x] = (byte)biome;
            }
        }

        private static int GetStockBiomeIndex(
            NativeArray<Color32> biomeColors,
            Color32 c00,
            Color32 c10,
            Color32 c01,
            Color32 c11,
            int nonExactThreshold
        )
        {
            bool anyNear = false;
            int nearIndex = 0;
            int nearMag = int.MaxValue;
            int allIndex = 0;
            int allMag = int.MaxValue;

            // Iterate in reverse to match the tie-breaking of GetBiomeIndexStockBilinearSampling.
            for (int i = biomeColors.Length; i-- > 0;)
            {
                Color32 biomeColor = biomeColors[i];
                int mag = RGBEuclideanDiff(c00, biomeColor);

                if (RGBEquals(biomeColor, c00)
                    || RGBEquals(biomeColor, c10)
                    || RGBEquals(biomeColor, c01)
                    || RGBEquals(biomeColor, c11))
                {
                    anyNear = true;
                    if (mag < nearMag && mag < nonExactThreshold)
                    {
                        nearIndex = i;
                        nearMag = mag;
                    }
                }

                if (mag < allMag && mag < nonExactThreshold)
                {
                    allIndex = i;
                    allMag = mag;
                }
            }

            return anyNear ? nearIndex : allIndex;
        }

        private static int RGBEuclideanDiff(Color32 c1, Color32 c2)
        {
            int r = c1.r - c2.r;
            int g = c1.g - c2.g;
            int b = c1.b - c2.b;
            return r * r + g * g + b * b;
        }

        private static bool Equals(Color32 a, Color32 b)
        {
            return *(uint*)&a == *(uint*)&b;
        }

        /// <summary>
        /// Compare only the RGB channels. The stock sampler treats all pixels as opaque.
        /// </summary>
        private static bool RGBEquals(Color32 a, Color32 b)
        {
            return ((*(uint*)&a ^ *(uint*)&b) & 0x00FFFFFFu) == 0;
        }
    }

    unsafe struct UpdateBadPixelCountJob : IJob
    {
        public ObjectHandle<MapInfo> handle;
        [ReadOnly]
        [DeallocateOnJobCompletion]
        public NativeArray<int> badPixelsCount;

        public void Execute()
        {
            using var _guard = handle;
            var info = handle.Target;

            info.badPixelsCount = badPixelsCount[0];
        }
    }

    // The default value set by the stock CBAttributeMapSO constructor.
    internal const float DefaultNonExactThreshold = -1f;

    internal void CreateMap(MapInfo info)
    {
        info.handle.Complete();

        if (info.badPixelsCount > 0)
        {
            int size = info.width * info.height;
            Logger.Active.Log($"Loading {name} : {info.badPixelsCount} ({(info.badPixelsCount / (float)size):P3}) pixels not matching a biome color, check the biome texture and biome definitions.");
        }

        _name = name;
        _width = info.width;
        _height = info.height;
        _bpp = 1;
        _rowWidth = _width;
        _data = info.data;
        _isCompiled = true;
        Attributes = info.attributes;
        quantization = info.quantization;
    }

    internal static MapInfo ConvertFromCPUTexture(
        MapAttribute[] attributes,
        CPUTexture2D texture,
        float nonExactThreshold = DefaultNonExactThreshold)
    {
        switch (texture)
        {
            case CPUTexture2D<CPUTexture2D.KopernicusPalette4> palette4:
                return ScheduleConvertFromTexture(palette4.Texture, attributes, nonExactThreshold);
            case CPUTexture2D<CPUTexture2D.KopernicusPalette8> palette8:
                return ScheduleConvertFromTexture(palette8.Texture, attributes, nonExactThreshold);
            case CPUTexture2D<CPUTexture2D.RGBA32> rgba32:
                return ScheduleConvertFromTexture(rgba32.Texture, attributes, nonExactThreshold);
            case CPUTexture2D<CPUTexture2D.RGB24> rgb24:
                return ScheduleConvertFromTexture(rgb24.Texture, attributes, nonExactThreshold);
            case CPUTexture2D<CPUTexture2D.R8> r8:
                return ScheduleConvertFromTexture(r8.Texture, attributes, nonExactThreshold);

            default:
                var pixels = texture.GetPixels32(0, Allocator.Persistent);
                try
                {
                    var info = ScheduleConvertFromTexture(
                        new CPUTexture2D.RGBA32(
                            pixels.Reinterpret<byte>(sizeof(byte) * 4),
                            texture.Width,
                            texture.Height,
                            1
                        ),
                        attributes,
                        nonExactThreshold
                    );

                    info.handle = pixels.Dispose(info.handle);
                    pixels = default;
                    return info;
                }
                finally
                {
                    if (pixels.IsCreated)
                        pixels.Dispose();
                }
        }
    }

    static unsafe MapInfo ScheduleConvertFromTexture<TTex>(
        TTex texture,
        MapAttribute[] attributes,
        float nonExactThreshold)
    where TTex : unmanaged, ICPUTexture2D
    {
        var info = new MapInfo();
        info.data = new byte[texture.Width * texture.Height];
        info.width = texture.Width;
        info.height = texture.Height;
        info.attributes = attributes;

        var gchandle = new ObjectHandle<byte[]>(info.data, GCHandleType.Pinned);
        var biomeColors = new NativeArray<Color32>(attributes.Length, Allocator.Persistent);
        var badPixelsCount = new NativeArray<int>(1, Allocator.Persistent);

        try
        {
            // The texture contains the colors from before quantization, so
            // copy them before QuantizeBiomeColors rewrites them in place.
            for (int i = 0; i < attributes.Length; ++i)
                biomeColors[i] = attributes[i].mapColor;

            info.quantization = QuantizeBiomeColors(attributes);

            // This is really only safe because we just pinned the array above
            NativeArray<byte> output;
            fixed (byte* poutput = info.data)
            {
                output = NativeArrayUnsafeUtility.ConvertExistingDataToNativeArray<byte>(
                    poutput,
                    info.data.Length,
                    Allocator.Invalid
                );
            }

            var job = new ConvertFromTexture<TTex>
            {
                texture = texture,
                badPixelsCount = (int*)badPixelsCount.GetUnsafePtr(),
                output = output,
                biomeColors = biomeColors,
                nonExactThreshold = nonExactThreshold
            };

            var handle = job.Schedule(texture.Height, Math.Max(texture.Width / 128, 1));
            biomeColors = default;

            handle = new UpdateBadPixelCountJob
            {
                handle = new(info),
                badPixelsCount = badPixelsCount
            }.Schedule(handle);
            badPixelsCount = default;

            handle = gchandle.Dispose(handle);
            gchandle = default;

            info.handle = handle;
            return info;
        }
        finally
        {
            gchandle.Dispose();
            if (biomeColors.IsCreated)
                biomeColors.Dispose();
            if (badPixelsCount.IsCreated)
                badPixelsCount.Dispose();
        }
    }
}
