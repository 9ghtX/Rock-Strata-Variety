/*
*    CONCEPT:
*        Precompute rock strata noise distributions in the column, sum them up, and then distribute each rock group's allocated thickness (per Geologic Province)
*        among each rock type proportionally, according to their percentage of the total noise distribution sum.
*
*        Generate rock groups in order: volcanic, sedimentary, metamorphic, and then igneous. Igneous typically dominates all other rock groups in vanilla generation,
*        as it has a max thickness of 255 in every Geologic Province, so this allows the other rock groups to shine through. This is good for tall world heights, though.
*
*        Vanilla noise maps are unchanged. This only generates what should already be there, by preventing rock strata from interfering with each other
*        and edging out strata that come later in the variants list in Vintagestory/assets/survival/worldgen/rockstrata.json.
*        
*        This means that /wgen pos rockstrata should be more accurate to the actual rocks present in a column. It shows exactly what can generate given noise distributions,
*        but is often wrong about what is there in vanilla. There may still be missing rock types, because strata less than 2 blocks thick are culled before generation.
*        If a rock type doesn't have a high enough percentage of the noise sum to generate >= 2 blocks thick, it will be left out. 
*        This is vanilla behavior, and I left it in, as it prevents things from getting too "stripey".
*
*    NOTES:
*        - Geologicprovinces.json may still need tweaking to adjust the dominance of igneous rock types and allow thicker metamorphic layers (they are very thin & rare by default).
*        - Rockstrata.json will likely need reordering to form realistic & logical strata orders. The orders that strata generate in are deterministic --  i.e. if claystone and sandstone both generate,
*            the former will always be above the latter. This ensures smooth, continuous rock layers, but some consideration should be made to their order.
*        - Bauxite shouldn't be metamorphic, it's sedimentary.
*        - Never seen Phyllite? It's honestly not that rare in my testing, it's just always buried underneath all the igneous layers because it generates Bottom-up (from the mantle),
*            and it generates before every igneous rock. So, it's guaranteed to be stuck at the very bottom, 100% of the time. Worth digging for, if you like the novelty!
*
*        None of the above issues are within the scope of this mod, though. I wanted it to be as lightweight and focused as possible. I may release other json patches to address them.
*        
*    COMPATIBILITY:
*        - This patch should be fully compatible with mods that add new rock types, ores, etc. (e.g. small_fern's Geology Additions), and should greatly improve the likelihood of new rocks generating.
*        - This patch *WILL* be *FULLY INCOMPATIBLE* with any mod that overwrites or modifies GenRockStrataNew.genBlockColumn(). None yet do so, as far as I know, but beware.
*
*        Apologies for messy code, I am not a professional, and this is my first time programming in C#. Let me know if I've done anything stupid, please!
*
*    By: chisps
*/

using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.API.MathTools;
using Vintagestory.API.Datastructures;
using System;
using HarmonyLib;
using Vintagestory.ServerMods;
using Vintagestory.ServerMods.NoObf;

namespace rockstratavariety
{
    [HarmonyPatch]
    public class rockstratavarietyModSystem : ModSystem
    {
        public static ICoreAPI api;
        public Harmony harmony;

        // rock strata by group: sed = 0, met = 1, ig = 2, volc = 3
        internal static System.Collections.Generic.List<int>[] rockIdsByGroup = null;

        public override double ExecuteOrder()
        {
            return 0.5;
        }

        private static bool IsValidRockGroup(int rockGroup)
        {
            return rockGroup >= 0 && rockGroup < 4;
        }

        private static void buildRockTypeDirectory(RockStrataConfig strata)
        {
            rockIdsByGroup = new System.Collections.Generic.List<int>[4];
            rockIdsByGroup[0] = new System.Collections.Generic.List<int>();
            rockIdsByGroup[1] = new System.Collections.Generic.List<int>();
            rockIdsByGroup[2] = new System.Collections.Generic.List<int>();
            rockIdsByGroup[3] = new System.Collections.Generic.List<int>();

            if (strata?.Variants == null)
            {
                api?.Logger?.Warning("[RockStrataVariety] Cannot build rock directory: strata or strata.Variants is null");
                return;
            }

            for (int strataId = 0; strataId < strata.Variants.Length; strataId++)
            {
                RockStratum rockStratum = strata.Variants[strataId];
                if (rockStratum == null)
                {
                    api?.Logger?.Warning("[RockStrataVariety] strata.Variants[{0}] is null", strataId);
                    continue;
                }

                int rockGroup = (int)rockStratum.RockGroup;
                if (!IsValidRockGroup(rockGroup))
                {
                    api?.Logger?.Warning("[RockStrataVariety] Unknown rock group {0} for strataId {1}", rockGroup, strataId);
                    continue;
                }

                rockIdsByGroup[rockGroup].Add(strataId);
            }

            api?.Logger?.Event("[RockStrataVariety] Built rock directory: {0} variants", strata.Variants.Length);
        }

        public override void Start(ICoreAPI api)
        {
            api.Logger.Notification("Attempting rockstrata generation patch for: " + api.Side);

            rockstratavarietyModSystem.api = api;

            if (!Harmony.HasAnyPatches(Mod.Info.ModID))
            {
                harmony = new Harmony(Mod.Info.ModID);
                api.Logger.Event("Applying rockstrata generation patch.");
                harmony.PatchAll();
            }
            else
            {
                api.Logger.Event("Rockstrata generation patch not applied for this side (this is expected for Client side!)");
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(GenRockStrataNew), "genBlockColumn")]
        public static bool blockColumnChanged(
            GenRockStrataNew __instance,
            IServerChunk[] chunks,
            int chunkX,
            int chunkZ,
            int lx,
            int lz,
            ushort[] ___heightMap,
            ref float[] ___rockGroupMaxThickness,
            ref float[] ___rockGroupCurrentThickness,
            GeologicProvinces ___provinces,
            ref LerpedWeightedIndex2DMap ___map,
            float ___chunkInRegionX,
            float ___lerpMapInv,
            float ___chunkInRegionZ,
            SimplexNoise ___distort2dx,
            SimplexNoise ___distort2dz,
            RockStrataConfig ___strata,
            IMapChunk ___mapChunk,
            int ___regionChunkSize,
            int ___rdx,
            int ___rdz
        )
        {
            try
            {
                if (__instance == null || chunks == null || chunks.Length == 0)
                {
                    return false;
                }

                if (___heightMap == null || ___heightMap.Length == 0)
                {
                    api?.Logger?.Warning("[RockStrataVariety] heightMap is null or empty");
                    return false;
                }

                if (___rockGroupMaxThickness == null || ___rockGroupMaxThickness.Length < 4)
                {
                    api?.Logger?.Warning("[RockStrataVariety] rockGroupMaxThickness is null or too short");
                    return false;
                }

                if (___rockGroupCurrentThickness == null || ___rockGroupCurrentThickness.Length < 4)
                {
                    api?.Logger?.Warning("[RockStrataVariety] rockGroupCurrentThickness is null or too short");
                    return false;
                }

                if (___provinces?.Variants == null || ___provinces.Variants.Length == 0)
                {
                    api?.Logger?.Warning("[RockStrataVariety] provinces are null or empty");
                    return false;
                }

                if (___strata?.Variants == null || ___strata.Variants.Length == 0)
                {
                    api?.Logger?.Warning("[RockStrataVariety] strata are null or empty");
                    return false;
                }

                if (rockIdsByGroup == null)
                {
                    buildRockTypeDirectory(___strata);
                }

                if (rockIdsByGroup == null)
                {
                    api?.Logger?.Warning("[RockStrataVariety] rockIdsByGroup was not initialized");
                    return false;
                }

                // clamp local coords just in case
                lx = GameMath.Clamp(lx, 0, 31);
                lz = GameMath.Clamp(lz, 0, 31);

                int hmIndex = lz * 32 + lx;
                if (hmIndex < 0 || hmIndex >= ___heightMap.Length)
                {
                    api?.Logger?.Warning("[RockStrataVariety] heightMap index out of range: {0}, len={1}, lx={2}, lz={3}", hmIndex, ___heightMap.Length, lx, lz);
                    return false;
                }

                int num = (int)___heightMap[hmIndex];
                int ylower = 1;

                // Important: top-most valid block position must stay inside provided chunk column.
                int maxYFromChunks = chunks.Length * 32 - 1;
                int yupper = Math.Min(num - 1, maxYFromChunks);

                if (yupper < ylower)
                {
                    return false;
                }

                int rockBlockId = __instance.rockBlockId;

                ___rockGroupMaxThickness[0] = 0f;
                ___rockGroupMaxThickness[1] = 0f;
                ___rockGroupMaxThickness[2] = 0f;
                ___rockGroupMaxThickness[3] = 0f;

                ___rockGroupCurrentThickness[0] = 0f;
                ___rockGroupCurrentThickness[1] = 0f;
                ___rockGroupCurrentThickness[2] = 0f;
                ___rockGroupCurrentThickness[3] = 0f;

                float[] indices = new float[___provinces.Variants.Length];
                ___map.WeightsAt(
                    ___chunkInRegionX + lx * ___lerpMapInv,
                    ___chunkInRegionZ + lz * ___lerpMapInv,
                    indices
                );

                for (int i = 0; i < indices.Length; i++)
                {
                    float w = indices[i];
                    if (w == 0f) continue;

                    if (i < 0 || i >= ___provinces.Variants.Length || ___provinces.Variants[i] == null)
                    {
                        continue;
                    }

                    GeologicProvinceRockStrata[] localstrata = ___provinces.Variants[i].RockStrataIndexed;
                    if (localstrata == null || localstrata.Length < 4)
                    {
                        api?.Logger?.Warning("[RockStrataVariety] Province {0} has invalid RockStrataIndexed", i);
                        continue;
                    }

                    if (localstrata[0] != null) ___rockGroupMaxThickness[0] += localstrata[0].ScaledMaxThickness * w;
                    if (localstrata[1] != null) ___rockGroupMaxThickness[1] += localstrata[1].ScaledMaxThickness * w;
                    if (localstrata[2] != null) ___rockGroupMaxThickness[2] += localstrata[2].ScaledMaxThickness * w;
                    if (localstrata[3] != null) ___rockGroupMaxThickness[3] += localstrata[3].ScaledMaxThickness * w;
                }

                float distx = ___distort2dx != null ? (float)___distort2dx.Noise(chunkX * 32 + lx, chunkZ * 32 + lz) : 0f;
                float distz = ___distort2dz != null ? (float)___distort2dz.Noise(chunkX * 32 + lx, chunkZ * 32 + lz) : 0f;
                float thicknessDistort = GameMath.Clamp((distx + distz) / 30f, 0.9f, 1.1f);

                float[] rockGroupNoiseThickness = new float[4];
                rockGroupNoiseThickness[0] = 0f;
                rockGroupNoiseThickness[1] = 0f;
                rockGroupNoiseThickness[2] = 0f;
                rockGroupNoiseThickness[3] = 0f;

                float[] strataWeightedThickness = new float[___strata.Variants.Length];

                var rockStrataMaps = ___mapChunk?.MapRegion?.RockStrata;

                for (int strataId = 0; strataId < ___strata.Variants.Length; strataId++)
                {
                    RockStratum rockStratum = ___strata.Variants[strataId];
                    if (rockStratum == null)
                    {
                        strataWeightedThickness[strataId] = 0f;
                        continue;
                    }

                    int rockGroup = (int)rockStratum.RockGroup;
                    if (!IsValidRockGroup(rockGroup))
                    {
                        api?.Logger?.Warning("[RockStrataVariety] Unknown rock group {0} for strataId {1}", rockGroup, strataId);
                        strataWeightedThickness[strataId] = 0f;
                        continue;
                    }

                    if (rockStrataMaps == null || strataId >= rockStrataMaps.Length || rockStrataMaps[strataId] == null)
                    {
                        strataWeightedThickness[strataId] = 0f;
                        continue;
                    }

                    IntDataMap2D wrockMap = rockStrataMaps[strataId];

                    float wstep = (float)wrockMap.InnerSize / ___regionChunkSize;
                    float nx = ___rdx * wstep + wstep * (lx + distx) / 32f;
                    float nz = ___rdz * wstep + wstep * (lz + distz) / 32f;

                    nx = Math.Max(nx, -1.499f);
                    nz = Math.Max(nz, -1.499f);

                    float noiseThickness = wrockMap.GetIntLerpedCorrectly(nx, nz);
                    if (float.IsNaN(noiseThickness) || float.IsInfinity(noiseThickness) || noiseThickness < 0f)
                    {
                        noiseThickness = 0f;
                    }

                    strataWeightedThickness[strataId] = noiseThickness;
                    rockGroupNoiseThickness[rockGroup] += noiseThickness;
                }

                float[] rockGroupAdjMaxThickness = new float[4];
                for (int i = 0; i < 4; i++)
                {
                    rockGroupAdjMaxThickness[i] = Math.Min(rockGroupNoiseThickness[i], ___rockGroupMaxThickness[i] * thicknessDistort);
                    if (rockGroupAdjMaxThickness[i] < 0f || float.IsNaN(rockGroupAdjMaxThickness[i]) || float.IsInfinity(rockGroupAdjMaxThickness[i]))
                    {
                        rockGroupAdjMaxThickness[i] = 0f;
                    }
                }

                int totalColumnHeight = yupper - ylower + 1;
                float remainingHeight = totalColumnHeight - (rockGroupAdjMaxThickness[0] + rockGroupAdjMaxThickness[1] + rockGroupAdjMaxThickness[3]);
                remainingHeight *= 1.2f;
                if (remainingHeight < 0f) remainingHeight = 0f;

                rockGroupAdjMaxThickness[2] = Math.Min(remainingHeight, rockGroupAdjMaxThickness[2]);
                if (rockGroupAdjMaxThickness[2] < 0f || float.IsNaN(rockGroupAdjMaxThickness[2]) || float.IsInfinity(rockGroupAdjMaxThickness[2]))
                {
                    rockGroupAdjMaxThickness[2] = 0f;
                }

                for (int strataId = 0; strataId < ___strata.Variants.Length; strataId++)
                {
                    RockStratum rockStratum = ___strata.Variants[strataId];
                    if (rockStratum == null)
                    {
                        strataWeightedThickness[strataId] = 0f;
                        continue;
                    }

                    int rockGroup = (int)rockStratum.RockGroup;
                    if (!IsValidRockGroup(rockGroup))
                    {
                        strataWeightedThickness[strataId] = 0f;
                        continue;
                    }

                    float groupNoise = rockGroupNoiseThickness[rockGroup];
                    if (groupNoise <= 0f || float.IsNaN(groupNoise) || float.IsInfinity(groupNoise))
                    {
                        strataWeightedThickness[strataId] = 0f;
                        continue;
                    }

                    float rockTypePercentageOfGroup = strataWeightedThickness[strataId] / groupNoise;
                    float weightedThickness = rockTypePercentageOfGroup * rockGroupAdjMaxThickness[rockGroup];

                    if (float.IsNaN(weightedThickness) || float.IsInfinity(weightedThickness) || weightedThickness < 0f)
                    {
                        strataWeightedThickness[strataId] = 0f;
                    }
                    else
                    {
                        strataWeightedThickness[strataId] = weightedThickness;
                    }
                }

                int[] genOrder = new int[4];
                genOrder[0] = 3; // volcanic
                genOrder[1] = 0; // sedimentary
                genOrder[2] = 1; // metamorphic
                genOrder[3] = 2; // igneous

                bool finishedColumn = false;

                for (int genIndex = 0; genIndex < 4; genIndex++)
                {
                    int grp = genOrder[genIndex];
                    if (!IsValidRockGroup(grp))
                    {
                        continue;
                    }

                    if (rockIdsByGroup[grp] == null)
                    {
                        continue;
                    }

                    for (int groupIndex = 0; groupIndex < rockIdsByGroup[grp].Count; groupIndex++)
                    {
                        if (ylower > yupper)
                        {
                            finishedColumn = true;
                            break;
                        }

                        int rockStrataId = rockIdsByGroup[grp][groupIndex];
                        if (rockStrataId < 0 || rockStrataId >= ___strata.Variants.Length)
                        {
                            continue;
                        }

                        RockStratum stratum = ___strata.Variants[rockStrataId];
                        if (stratum == null)
                        {
                            continue;
                        }

                        float remainingGroupThickness = ___rockGroupMaxThickness[grp] * thicknessDistort - ___rockGroupCurrentThickness[grp];
                        if (float.IsNaN(remainingGroupThickness) || float.IsInfinity(remainingGroupThickness))
                        {
                            remainingGroupThickness = 0f;
                        }

                        if (remainingGroupThickness < 0f)
                        {
                            remainingGroupThickness = 0f;
                        }

                        float strataThickness = Math.Min(remainingGroupThickness, strataWeightedThickness[rockStrataId]);

                        if (stratum.RockGroup == EnumRockGroup.Sedimentary)
                        {
                            strataThickness -= Math.Max(0, yupper - TerraGenConfig.seaLevel) * 0.5f;
                        }

                        if (float.IsNaN(strataThickness) || float.IsInfinity(strataThickness) || strataThickness < 2f)
                        {
                            continue;
                        }

                        int blocksToPlace = (int)strataThickness;

                        for (int i = 0; i < blocksToPlace; i++)
                        {
                            if (ylower > yupper)
                            {
                                finishedColumn = true;
                                break;
                            }

                            ___rockGroupCurrentThickness[grp]++;

                            if (stratum.GenDir == EnumStratumGenDir.BottomUp)
                            {
                                int chunkY = ylower / 32;
                                if ((uint)chunkY >= (uint)chunks.Length || chunks[chunkY] == null || chunks[chunkY].Data == null)
                                {
                                    finishedColumn = true;
                                    break;
                                }

                                int lY = ylower - chunkY * 32;
                                if ((uint)lY >= 32u)
                                {
                                    finishedColumn = true;
                                    break;
                                }

                                int localIndex3D = (32 * lY + lz) * 32 + lx;
                                IChunkBlocks chunkBlockData = chunks[chunkY].Data;

                                if (chunkBlockData.GetBlockIdUnsafe(localIndex3D) == rockBlockId)
                                {
                                    chunkBlockData.SetBlockUnsafe(localIndex3D, stratum.BlockId);
                                }

                                ylower++;
                            }
                            else
                            {
                                int chunkY2 = yupper / 32;
                                if ((uint)chunkY2 >= (uint)chunks.Length || chunks[chunkY2] == null || chunks[chunkY2].Data == null)
                                {
                                    finishedColumn = true;
                                    break;
                                }

                                int lY2 = yupper - chunkY2 * 32;
                                if ((uint)lY2 >= 32u)
                                {
                                    finishedColumn = true;
                                    break;
                                }

                                int localIndex3D2 = (32 * lY2 + lz) * 32 + lx;
                                IChunkBlocks chunkBlockData2 = chunks[chunkY2].Data;

                                if (chunkBlockData2.GetBlockIdUnsafe(localIndex3D2) == rockBlockId)
                                {
                                    chunkBlockData2.SetBlockUnsafe(localIndex3D2, stratum.BlockId);
                                }

                                yupper--;
                            }
                        }

                        if (finishedColumn) break;
                    }

                    if (finishedColumn) break;
                }

                return false;
            }
            catch (Exception ex)
            {
                api?.Logger?.Error("[RockStrataVariety] Exception in blockColumnChanged: {0}", ex);
                return true;
            }
        }

        public override void Dispose()
        {
            harmony?.UnpatchAll(Mod.Info.ModID);
            api.Logger.Event("Successfully removed rockstrata generation patch!");
        }
    }
}