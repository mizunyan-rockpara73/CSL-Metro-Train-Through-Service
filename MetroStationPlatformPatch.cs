using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace MetroTrainThroughMod
{
    internal static class MetroStationPlatformPatch
    {
        private struct StationBackup
        {
            public TransportStationAI AI;
            public TransportInfo OriginalSecondary;
        }

        private static readonly List<StationBackup> _swappedStations = new List<StationBackup>();
        private static TransportInfo _modifiedTrainInfo;
        private static ItemClass.Layer _originalStationLayer;

        public static void Apply(Harmony harmony)
        {
            try
            {
                MethodInfo simStep = AccessTools.Method(typeof(TransportTool), "SimulationStep");
                MethodInfo onGui = AccessTools.Method(typeof(TransportTool), "OnToolGUI", new Type[] { typeof(Event) });

                HarmonyMethod prefix = new HarmonyMethod(typeof(MetroStationPlatformPatch), nameof(Prefix));
                HarmonyMethod finalizer = new HarmonyMethod(typeof(MetroStationPlatformPatch), nameof(Finalizer));

                if (simStep != null)
                {
                    harmony.Patch(simStep, prefix: prefix, finalizer: finalizer);
                }
                if (onGui != null)
                {
                    harmony.Patch(onGui, prefix: prefix, finalizer: finalizer);
                }

                Debug.Log("[MetroTrainThroughMod] MetroStationPlatformPatch applied.");
            }
            catch (Exception ex)
            {
                Debug.LogError("[MetroTrainThroughMod] MetroStationPlatformPatch error: " + ex);
            }
        }

        public static void Prefix(TransportTool __instance)
        {
            Restore();

            if (__instance == null || __instance.m_prefab == null)
            {
                return;
            }

            TransportInfo prefab = __instance.m_prefab;
            if (prefab.m_transportType != TransportInfo.TransportType.Train)
            {
                return;
            }

            // 1. Train路線ツール中のみ、地下メトロ駅レイヤーを検知対象に含める
            _modifiedTrainInfo = prefab;
            _originalStationLayer = prefab.m_stationLayer;
            prefab.m_stationLayer |= ItemClass.Layer.MetroTunnels | ItemClass.Layer.PublicTransport;

            // 2. Metro専用駅の副次対応種別にTrainを一時セットし、全ホームを認識させる
            int count = PrefabCollection<BuildingInfo>.LoadedCount();
            for (uint i = 0; i < count; i++)
            {
                BuildingInfo bInfo = PrefabCollection<BuildingInfo>.GetLoaded(i);
                if (bInfo == null) continue;

                TransportStationAI stationAI = bInfo.m_buildingAI as TransportStationAI;
                if (stationAI == null || stationAI.m_transportInfo == null) continue;

                if (stationAI.m_transportInfo.m_transportType == TransportInfo.TransportType.Metro &&
                    stationAI.m_secondaryTransportInfo == null)
                {
                    _swappedStations.Add(new StationBackup
                    {
                        AI = stationAI,
                        OriginalSecondary = stationAI.m_secondaryTransportInfo
                    });
                    stationAI.m_secondaryTransportInfo = prefab;
                }
            }
        }

        public static void Finalizer()
        {
            Restore();
        }

        private static void Restore()
        {
            if (_modifiedTrainInfo != null)
            {
                _modifiedTrainInfo.m_stationLayer = _originalStationLayer;
                _modifiedTrainInfo = null;
            }

            if (_swappedStations.Count > 0)
            {
                for (int i = 0; i < _swappedStations.Count; i++)
                {
                    StationBackup backup = _swappedStations[i];
                    if (backup.AI != null)
                    {
                        backup.AI.m_secondaryTransportInfo = backup.OriginalSecondary;
                    }
                }
                _swappedStations.Clear();
            }
        }
    }
}