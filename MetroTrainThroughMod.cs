using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using CitiesHarmony.API;
using HarmonyLib;
using ICities;
using UnityEngine;

namespace MetroTrainThroughMod
{
    public class ModInfo : IUserMod
    {
        public string Name
        {
            get { return "Metro-Train Through Service"; }
        }

        public string Description
        {
            get { return "Enables direct track connections and through-service operations between Train and Metro networks (MOM compatible)."; }
        }

        public void OnEnabled()
        {
            HarmonyHelper.DoOnHarmonyReady(() => Patcher.PatchAll());
        }

        public void OnDisabled()
        {
            if (HarmonyHelper.IsHarmonyInstalled)
            {
                Patcher.UnpatchAll();
            }
        }
    }

    public static class Patcher
    {
        private const string HarmonyId = "com.throughservice.metrotrain";
        private static bool patched = false;
        private static readonly HashSet<MethodBase> patchedNetAIMethods = new HashSet<MethodBase>();

        public static void PatchAll()
        {
            if (!patched)
            {
                patched = true;
                var harmony = new Harmony(HarmonyId);

                // 1. 線路敷設ツール（NetTool）使用中のみ、異種レールの接続クラスを一時統一して即復元
                try
                {
                    string[] netToolMethods = new string[] { "SimulationStep", "OnToolUpdate", "OnToolGUI" };
                    var netPrefix = new HarmonyMethod(typeof(NetToolClassSwapPatch), "Prefix");
                    var netFinalizer = new HarmonyMethod(typeof(NetToolClassSwapPatch), "Finalizer");

                    for (int i = 0; i < netToolMethods.Length; i++)
                    {
                        MethodInfo m = AccessTools.Method(typeof(NetTool), netToolMethods[i]);
                        if (m != null)
                        {
                            harmony.Patch(m, prefix: netPrefix, finalizer: netFinalizer);
                        }
                    }

                    // NetTool.CreateNode の全オーバーロードをパッチ（ノード接続・分岐時の CannotCrossTrack 誤判定を解除）
                    var createNodePostfix = new HarmonyMethod(typeof(NetToolCreateNodePatch), "Postfix");
                    MethodInfo[] allNetToolMethods = typeof(NetTool).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
                    int createNodeCount = 0;
                    for (int i = 0; i < allNetToolMethods.Length; i++)
                    {
                        MethodInfo m = allNetToolMethods[i];
                        if (m.Name == "CreateNode" && m.ReturnType == typeof(ToolBase.ToolErrors))
                        {
                            harmony.Patch(m, postfix: createNodePostfix);
                            createNodeCount++;
                        }
                    }
                    Debug.Log("[MetroTrainThroughMod] Patched NetTool.CreateNode overloads: " + createNodeCount);

                    // デバッグ用：OnToolUpdate の末尾でエラーをログ出力（RaycastFailed除外）
                    MethodInfo onToolUpdate = AccessTools.Method(typeof(NetTool), "OnToolUpdate");
                    if (onToolUpdate != null)
                    {
                        harmony.Patch(onToolUpdate, postfix: new HarmonyMethod(typeof(NetToolDebugLogPatch), "Postfix")
                        {
                            priority = Priority.Last
                        });
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogError("[MetroTrainThroughMod] NetTool patch error: " + ex);
                }

                // 2. 路線ツール（TransportTool）使用中のみ、正規の線路接続クラスを一時適用して即復元
                try
                {
                    string[] transportToolMethods = new string[] { "SimulationStep", "OnToolUpdate", "OnToolGUI" };
                    var toolPrefix = new HarmonyMethod(typeof(TransportToolClassSwapPatch), "Prefix");
                    var toolFinalizer = new HarmonyMethod(typeof(TransportToolClassSwapPatch), "Finalizer");

                    for (int i = 0; i < transportToolMethods.Length; i++)
                    {
                        MethodInfo m = AccessTools.Method(typeof(TransportTool), transportToolMethods[i]);
                        if (m != null)
                        {
                            harmony.Patch(m, prefix: toolPrefix, finalizer: toolFinalizer);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogError("[MetroTrainThroughMod] TransportTool patch error: " + ex);
                }

                // Metro駅での複数ホーム選択＆クロス駅の下層ホーム対応
                MetroStationPlatformPatch.Apply(harmony);

                // 3. NetInfo.Lane.CheckType を安全にパッチ（メトロ地下駅レーンでのTrain弾き防止）
                try
                {
                    MethodInfo[] laneMethods = typeof(NetInfo.Lane).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    for (int i = 0; i < laneMethods.Length; i++)
                    {
                        MethodInfo m = laneMethods[i];
                        if (m.Name != "CheckType") continue;

                        ParameterInfo[] ps = m.GetParameters();
                        if ((ps.Length == 1 || ps.Length == 2) && ps[0].ParameterType == typeof(VehicleInfo.VehicleType))
                        {
                            harmony.Patch(m, postfix: new HarmonyMethod(typeof(LaneCheckTypePatch), "Postfix1"));
                        }
                        else if (ps.Length == 3 &&
                                 ps[0].ParameterType == typeof(VehicleInfo.VehicleType) &&
                                 ps[1].ParameterType == typeof(VehicleInfo.VehicleCategoryPart1))
                        {
                            harmony.Patch(m, postfix: new HarmonyMethod(typeof(LaneCheckTypePatch), "Postfix3"));
                        }
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogError("[MetroTrainThroughMod] Lane.CheckType patch error: " + ex);
                }

                // 4. TrainAI.SimulationStep で列車が踏み入れるセグメント・目標駅のNetInfoを保証
                try
                {
                    MethodInfo trainSimStep = AccessTools.Method(typeof(TrainAI), "SimulationStep",
                        new Type[] { typeof(ushort), typeof(Vehicle).MakeByRefType(), typeof(Vector3) });
                    if (trainSimStep != null)
                    {
                        harmony.Patch(trainSimStep, prefix: new HarmonyMethod(typeof(TrainSimulationStepPatch), "Prefix"));
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogError("[MetroTrainThroughMod] TrainAI.SimulationStep patch error: " + ex);
                }

                // 5. TrainAI / PassengerTrainAI の StartPathFind 実行中だけスコープを有効化
                try
                {
                    var scopePrefix = new HarmonyMethod(typeof(TrainPathFindScope), "Prefix");
                    var scopeFinalizer = new HarmonyMethod(typeof(TrainPathFindScope), "Finalizer");
                    Type[] trainTypes = new Type[] { typeof(TrainAI), typeof(PassengerTrainAI) };

                    for (int t = 0; t < trainTypes.Length; t++)
                    {
                        MethodInfo[] methods = trainTypes[t].GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                        for (int i = 0; i < methods.Length; i++)
                        {
                            if (methods[i].Name == "StartPathFind")
                            {
                                harmony.Patch(methods[i], prefix: scopePrefix, finalizer: scopeFinalizer);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogError("[MetroTrainThroughMod] StartPathFind scope patch error: " + ex);
                }

                // 6. StartPathFind スコープ内限定で PathManager.FindPathPosition の地下許可・SubService・VehicleType制限を解除
                try
                {
                    var pAllowUG = new HarmonyMethod(typeof(FindPathPositionScopePatch), "PrefixAllowUnderground");
                    var pUGTarget = new HarmonyMethod(typeof(FindPathPositionScopePatch), "PrefixUndergroundTarget");
                    var pSubService = new HarmonyMethod(typeof(FindPathPositionScopePatch), "PrefixSubService");
                    var pVehicleType = new HarmonyMethod(typeof(FindPathPositionScopePatch), "PrefixVehicleType");

                    MethodInfo[] pmMethods = typeof(PathManager).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
                    for (int i = 0; i < pmMethods.Length; i++)
                    {
                        MethodInfo m = pmMethods[i];
                        if (m.Name != "FindPathPosition") continue;

                        ParameterInfo[] ps = m.GetParameters();
                        bool hasAllowUG = false;
                        bool hasUGTarget = false;
                        bool hasSubService = false;
                        bool hasVehicleType = false;

                        for (int p = 0; p < ps.Length; p++)
                        {
                            if (ps[p].ParameterType == typeof(bool) && !ps[p].IsOut)
                            {
                                if (ps[p].Name == "allowUnderground") hasAllowUG = true;
                                else if (ps[p].Name == "undergroundTarget") hasUGTarget = true;
                            }
                            else if (ps[p].ParameterType == typeof(ItemClass.SubService) && !ps[p].IsOut && ps[p].Name == "subService")
                            {
                                hasSubService = true;
                            }
                            else if (ps[p].ParameterType == typeof(VehicleInfo.VehicleType) && !ps[p].IsOut && ps[p].Name == "vehicleType")
                            {
                                hasVehicleType = true;
                            }
                        }

                        if (hasAllowUG) harmony.Patch(m, prefix: pAllowUG);
                        if (hasUGTarget) harmony.Patch(m, prefix: pUGTarget);
                        if (hasSubService) harmony.Patch(m, prefix: pSubService);
                        if (hasVehicleType) harmony.Patch(m, prefix: pVehicleType);
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogError("[MetroTrainThroughMod] FindPathPosition patch error: " + ex);
                }

                Debug.Log("[MetroTrainThroughMod] Base Harmony patches applied successfully.");
            }

            // 7. NetAI および全派生クラス（MOMMetroTrackAI等を含む）の UpdateNodeFlags をパッチ
            PatchDynamicNetAIMethods();
        }

        public static void PatchDynamicNetAIMethods()
        {
            var harmony = new Harmony(HarmonyId);
            var nodeFlagsPostfix = new HarmonyMethod(typeof(TrackNodeFlagsPatch), "Postfix");

            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types = null;
                try { types = assembly.GetTypes(); }
                catch (ReflectionTypeLoadException rtle) { types = rtle.Types; }
                catch { continue; }

                if (types == null) continue;

                foreach (Type t in types)
                {
                    if (t == null || !typeof(NetAI).IsAssignableFrom(t)) continue;

                    MethodInfo[] methods;
                    try
                    {
                        methods = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                    }
                    catch { continue; }

                    for (int i = 0; i < methods.Length; i++)
                    {
                        MethodInfo m = methods[i];
                        if (m != null && m.Name == "UpdateNodeFlags" && !patchedNetAIMethods.Contains(m))
                        {
                            try
                            {
                                harmony.Patch(m, postfix: nodeFlagsPostfix);
                                patchedNetAIMethods.Add(m);
                            }
                            catch { }
                        }
                    }
                }
            }
        }

        public static void UnpatchAll()
        {
            if (!patched) return;
            var harmony = new Harmony(HarmonyId);
            harmony.UnpatchAll(HarmonyId);
            patchedNetAIMethods.Clear();
            patched = false;
        }
    }

    public static class NetToolCreateNodePatch
    {
        private static FieldInfo fControlPoints = AccessTools.Field(typeof(NetTool), "m_controlPoints");
        private static FieldInfo fControlPointCount = AccessTools.Field(typeof(NetTool), "m_controlPointCount");

        public static void Postfix(ref ToolBase.ToolErrors __result)
        {
            if ((__result & ToolBase.ToolErrors.CannotCrossTrack) == 0) return;

            NetTool netTool = ToolsModifierControl.toolController != null
                ? ToolsModifierControl.toolController.CurrentTool as NetTool
                : null;
            if (netTool == null || netTool.m_prefab == null || netTool.m_prefab.m_class == null) return;

            var sub = netTool.m_prefab.m_class.m_subService;
            if (sub != ItemClass.SubService.PublicTransportTrain &&
                sub != ItemClass.SubService.PublicTransportMetro) return;

            if (fControlPoints == null || fControlPointCount == null) return;

            int cpCount = (int)fControlPointCount.GetValue(netTool);
            NetTool.ControlPoint[] cps = fControlPoints.GetValue(netTool) as NetTool.ControlPoint[];
            if (cps == null) return;

            NetManager netManager = NetManager.instance;
            bool connectedToRail = false;

            for (int i = 0; i <= cpCount && i < cps.Length; i++)
            {
                if (cps[i].m_node != 0 && cps[i].m_node < NetManager.MAX_NODE_COUNT)
                {
                    NetNode node = netManager.m_nodes.m_buffer[cps[i].m_node];
                    for (int s = 0; s < 8; s++)
                    {
                        ushort segID = node.GetSegment(s);
                        if (segID == 0) continue;

                        NetInfo sInfo = netManager.m_segments.m_buffer[segID].Info;
                        if (IsTrainOrMetro(sInfo))
                        {
                            connectedToRail = true;
                            break;
                        }
                    }
                }
                else if (cps[i].m_segment != 0 && cps[i].m_segment < NetManager.MAX_SEGMENT_COUNT)
                {
                    NetInfo sInfo = netManager.m_segments.m_buffer[cps[i].m_segment].Info;
                    if (IsTrainOrMetro(sInfo))
                    {
                        connectedToRail = true;
                    }
                }

                if (connectedToRail) break;
            }

            if (connectedToRail)
            {
                __result &= ~ToolBase.ToolErrors.CannotCrossTrack;
            }
        }

        private static bool IsTrainOrMetro(NetInfo info)
        {
            if (info == null || info.m_class == null) return false;
            var s = info.m_class.m_subService;
            return s == ItemClass.SubService.PublicTransportTrain ||
                   s == ItemClass.SubService.PublicTransportMetro;
        }
    }

    public static class NetToolDebugLogPatch
    {
        private static float lastLogTime = -10f;
        private static FieldInfo fBuildErrors = AccessTools.Field(typeof(NetTool), "m_buildErrors");
        private static FieldInfo fControlPoints = AccessTools.Field(typeof(NetTool), "m_controlPoints");
        private static FieldInfo fControlPointCount = AccessTools.Field(typeof(NetTool), "m_controlPointCount");

        public static void Postfix(NetTool __instance)
        {
            if (__instance == null || __instance.m_prefab == null || __instance.m_prefab.m_class == null) return;

            var sub = __instance.m_prefab.m_class.m_subService;
            if (sub != ItemClass.SubService.PublicTransportTrain &&
                sub != ItemClass.SubService.PublicTransportMetro) return;

            if (Time.realtimeSinceStartup - lastLogTime < 1.5f) return;

            ToolBase.ToolErrors errors = ToolBase.ToolErrors.None;
            if (fBuildErrors != null)
            {
                object errObj = fBuildErrors.GetValue(__instance);
                if (errObj is ToolBase.ToolErrors) errors = (ToolBase.ToolErrors)errObj;
            }

            errors &= ~ToolBase.ToolErrors.RaycastFailed;
            if (errors == ToolBase.ToolErrors.None && !Input.GetKey(KeyCode.RightControl)) return;

            lastLogTime = Time.realtimeSinceStartup;

            NetInfo sel = __instance.m_prefab;
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("[MTTS-DEBUG] === NetTool Error Check ===");
            sb.AppendLine("  Errors: " + errors + " | Selected: " + sel.name);

            int cpCount = fControlPointCount != null ? (int)fControlPointCount.GetValue(__instance) : 0;
            NetTool.ControlPoint[] cps = fControlPoints != null ? fControlPoints.GetValue(__instance) as NetTool.ControlPoint[] : null;
            if (cps != null)
            {
                for (int i = 0; i <= cpCount && i < cps.Length; i++)
                {
                    sb.AppendLine("  CP[" + i + "]: pos=" + cps[i].m_position + " node=" + cps[i].m_node + " seg=" + cps[i].m_segment);
                }
            }

            Debug.Log(sb.ToString());
        }
    }

    public static class NetToolClassSwapPatch
    {
        private static int depth = 0;

        public static void Prefix(NetTool __instance, out bool __state)
        {
            __state = false;
            if (__instance == null || __instance.m_prefab == null || __instance.m_prefab.m_class == null) return;

            var sub = __instance.m_prefab.m_class.m_subService;
            if (sub == ItemClass.SubService.PublicTransportTrain ||
                sub == ItemClass.SubService.PublicTransportMetro)
            {
                depth++;
                if (depth == 1)
                {
                    ThroughHelper.EnsureNetInfoRegistered(__instance.m_prefab);
                    ItemClass targetClass = ThroughHelper.GetOriginalConnectionClass(__instance.m_prefab);
                    if (targetClass != null)
                    {
                        ThroughHelper.SwapAllRailConnectionClasses(targetClass);
                    }
                }
                __state = true;
            }
        }

        public static void Finalizer(bool __state)
        {
            if (!__state) return;
            depth--;
            if (depth <= 0)
            {
                depth = 0;
                ThroughHelper.RestoreAllRailConnectionClasses();
            }
        }
    }

    public static class TransportToolClassSwapPatch
    {
        private static int depth = 0;

        public static void Prefix(TransportTool __instance, out bool __state)
        {
            __state = false;
            if (__instance == null || __instance.m_prefab == null || __instance.m_prefab.m_class == null) return;

            var sub = __instance.m_prefab.m_class.m_subService;
            if (sub == ItemClass.SubService.PublicTransportTrain ||
                sub == ItemClass.SubService.PublicTransportMetro)
            {
                depth++;
                if (depth == 1)
                {
                    ThroughHelper.SwapRailConnectionClassForTransportTool(sub);
                }
                __state = true;
            }
        }

        public static void Finalizer(bool __state)
        {
            if (!__state) return;
            depth--;
            if (depth <= 0)
            {
                depth = 0;
                ThroughHelper.RestoreAllRailConnectionClasses();
            }
        }
    }

    public static class TrainPathFindScope
    {
        [ThreadStatic]
        private static int depth;

        public static bool IsActive
        {
            get { return depth > 0; }
        }

        public static void Prefix()
        {
            depth++;
        }

        public static void Finalizer()
        {
            if (depth > 0) depth--;
        }
    }

    public static class FindPathPositionScopePatch
    {
        public static void PrefixAllowUnderground(ref bool allowUnderground)
        {
            if (TrainPathFindScope.IsActive)
            {
                allowUnderground = true;
            }
        }

        public static void PrefixUndergroundTarget(ref bool undergroundTarget)
        {
            if (TrainPathFindScope.IsActive)
            {
                undergroundTarget = true;
            }
        }

        public static void PrefixSubService(ref ItemClass.SubService subService)
        {
            if (TrainPathFindScope.IsActive && subService == ItemClass.SubService.PublicTransportTrain)
            {
                subService = ItemClass.SubService.None;
            }
        }

        public static void PrefixVehicleType(ref VehicleInfo.VehicleType vehicleType)
        {
            if (TrainPathFindScope.IsActive && (vehicleType & VehicleInfo.VehicleType.Train) != 0)
            {
                vehicleType |= VehicleInfo.VehicleType.Metro;
            }
        }
    }

    public static class TrainSimulationStepPatch
    {
        public static void Prefix(ushort __0, ref Vehicle __1)
        {
            if (__0 == 0 || __1.m_leadingVehicle != 0) return;

            uint pathID = __1.m_path;
            if (pathID != 0 && pathID < PathManager.MAX_PATHUNIT_COUNT)
            {
                PathUnit unit = PathManager.instance.m_pathUnits.m_buffer[pathID];
                int count = unit.m_positionCount;
                for (int i = 0; i < count; i++)
                {
                    PathUnit.Position pos;
                    if (unit.GetPosition(i, out pos) && pos.m_segment != 0 && pos.m_segment < NetManager.MAX_SEGMENT_COUNT)
                    {
                        NetInfo info = NetManager.instance.m_segments.m_buffer[pos.m_segment].Info;
                        if (info != null && !ThroughHelper.IsProcessedNetInfo(info))
                        {
                            ThroughHelper.ApplyToNetInfo(info);
                        }
                    }
                }
            }

            ushort targetNode = __1.m_targetBuilding;
            if (targetNode != 0 && targetNode < NetManager.MAX_NODE_COUNT)
            {
                NetNode node = NetManager.instance.m_nodes.m_buffer[targetNode];
                for (int s = 0; s < 8; s++)
                {
                    ushort segID = node.GetSegment(s);
                    if (segID == 0) continue;

                    NetInfo segInfo = NetManager.instance.m_segments.m_buffer[segID].Info;
                    if (segInfo != null && !ThroughHelper.IsProcessedNetInfo(segInfo))
                    {
                        ThroughHelper.ApplyToNetInfo(segInfo);
                    }
                }
            }
        }
    }

    public static class LaneCheckTypePatch
    {
        public static void Postfix1(NetInfo.Lane __instance, VehicleInfo.VehicleType __0, ref bool __result)
        {
            if (__result || __instance == null) return;

            if ((__0 & VehicleInfo.VehicleType.Train) != 0 &&
                (__instance.m_vehicleType & VehicleInfo.VehicleType.Metro) != 0)
            {
                __result = true;
            }
        }

        public static void Postfix3(NetInfo.Lane __instance, VehicleInfo.VehicleType __0, VehicleInfo.VehicleCategoryPart1 __1, ref bool __result)
        {
            if (__result || __instance == null) return;

            if ((__0 & VehicleInfo.VehicleType.Train) != 0 &&
                (__instance.m_vehicleType & VehicleInfo.VehicleType.Metro) != 0)
            {
                if ((__1 & VehicleInfo.VehicleCategoryPart1.PassengerTrain) != 0)
                {
                    __result = true;
                }
            }
        }
    }

    public static class TrackNodeFlagsPatch
    {
        public static void Postfix(ushort nodeID, ref NetNode data)
        {
            int count = 0;
            NetManager netManager = NetManager.instance;

            for (int i = 0; i < 8; i++)
            {
                ushort segmentID = data.GetSegment(i);
                if (segmentID == 0) continue;

                NetInfo info = netManager.m_segments.m_buffer[segmentID].Info;
                if (info == null || info.m_class == null) continue;

                if (info.m_class.m_subService == ItemClass.SubService.PublicTransportTrain ||
                    info.m_class.m_subService == ItemClass.SubService.PublicTransportMetro)
                {
                    count++;
                }
            }

            if (count >= 2 && (data.m_flags & NetNode.Flags.End) != NetNode.Flags.None)
            {
                data.m_flags &= ~NetNode.Flags.End;
                if (count == 2)
                {
                    data.m_flags |= NetNode.Flags.Bend;
                }
                else
                {
                    data.m_flags |= NetNode.Flags.Junction;
                }
            }
        }
    }

    public static class ThroughHelper
    {
        private static ItemClass trainConnectionClass = null;
        private static ItemClass metroConnectionClass = null;
        private static readonly Dictionary<NetInfo, ItemClass> originalConnectionClasses = new Dictionary<NetInfo, ItemClass>();
        private static readonly HashSet<NetInfo> processedNetInfos = new HashSet<NetInfo>();

        public static bool IsProcessedNetInfo(NetInfo info)
        {
            return processedNetInfos.Contains(info);
        }

        public static void EnsureNetInfoRegistered(NetInfo info)
        {
            if (info == null || info.m_class == null) return;
            var sub = info.m_class.m_subService;
            if (sub != ItemClass.SubService.PublicTransportTrain &&
                sub != ItemClass.SubService.PublicTransportMetro) return;

            if (!originalConnectionClasses.ContainsKey(info))
            {
                ItemClass orig = info.m_connectionClass != null ? info.m_connectionClass : info.m_class;
                originalConnectionClasses[info] = orig;
            }
        }

        public static ItemClass GetTrainConnectionClass()
        {
            if (trainConnectionClass != null) return trainConnectionClass;

            NetInfo trainTrack = PrefabCollection<NetInfo>.FindLoaded("Train Track");
            if (trainTrack != null)
            {
                trainConnectionClass = GetOriginalConnectionClass(trainTrack);
            }
            return trainConnectionClass;
        }

        public static ItemClass GetMetroConnectionClass()
        {
            if (metroConnectionClass != null) return metroConnectionClass;

            NetInfo metroTrack = PrefabCollection<NetInfo>.FindLoaded("Metro Track");
            if (metroTrack != null)
            {
                metroConnectionClass = GetOriginalConnectionClass(metroTrack);
            }
            return metroConnectionClass;
        }

        public static ItemClass GetOriginalConnectionClass(NetInfo info)
        {
            if (info == null) return null;
            ItemClass orig;
            if (originalConnectionClasses.TryGetValue(info, out orig) && orig != null)
            {
                return orig;
            }
            return info.m_connectionClass != null ? info.m_connectionClass : info.m_class;
        }

        public static void SwapAllRailConnectionClasses(ItemClass targetClass)
        {
            if (targetClass == null) return;
            foreach (KeyValuePair<NetInfo, ItemClass> kv in originalConnectionClasses)
            {
                if (kv.Key == null || kv.Key.m_class == null || kv.Value == null) continue;
                kv.Key.m_connectionClass = targetClass;
            }
        }

        public static void SwapRailConnectionClassForTransportTool(ItemClass.SubService toolSubService)
        {
            if (toolSubService == ItemClass.SubService.PublicTransportTrain)
            {
                ItemClass trainClass = GetTrainConnectionClass();
                if (trainClass == null) return;

                foreach (KeyValuePair<NetInfo, ItemClass> kv in originalConnectionClasses)
                {
                    if (kv.Key != null)
                    {
                        kv.Key.m_connectionClass = trainClass;
                    }
                }
            }
            else if (toolSubService == ItemClass.SubService.PublicTransportMetro)
            {
                ItemClass metroClass = GetMetroConnectionClass();
                if (metroClass == null) return;

                foreach (KeyValuePair<NetInfo, ItemClass> kv in originalConnectionClasses)
                {
                    if (kv.Key != null && kv.Key.m_class != null &&
                        kv.Key.m_class.m_subService == ItemClass.SubService.PublicTransportTrain)
                    {
                        kv.Key.m_connectionClass = metroClass;
                    }
                }
            }
        }

        public static void RestoreAllRailConnectionClasses()
        {
            foreach (KeyValuePair<NetInfo, ItemClass> kv in originalConnectionClasses)
            {
                if (kv.Key != null && kv.Value != null)
                {
                    kv.Key.m_connectionClass = kv.Value;
                }
            }
        }

        public static void ApplyToAllPrefabs()
        {
            processedNetInfos.Clear();
            trainConnectionClass = null;
            metroConnectionClass = null;

            TransportInfo trainInfo = PrefabCollection<TransportInfo>.FindLoaded("Train");
            if (trainInfo == null) return;

            int netCount = PrefabCollection<NetInfo>.LoadedCount();
            for (int i = 0; i < netCount; i++)
            {
                ApplyToNetInfo(PrefabCollection<NetInfo>.GetLoaded((uint)i));
            }

            int buildingCount = PrefabCollection<BuildingInfo>.LoadedCount();
            for (int i = 0; i < buildingCount; i++)
            {
                BuildingInfo info = PrefabCollection<BuildingInfo>.GetLoaded((uint)i);
                if (info == null) continue;

                ApplyToStationAI(info.m_buildingAI as TransportStationAI, trainInfo);

                if (info.m_subBuildings != null)
                {
                    for (int j = 0; j < info.m_subBuildings.Length; j++)
                    {
                        BuildingInfo subInfo = info.m_subBuildings[j].m_buildingInfo;
                        if (subInfo != null)
                        {
                            ApplyToStationAI(subInfo.m_buildingAI as TransportStationAI, trainInfo);
                        }
                    }
                }
            }
        }

        public static void ApplyToNetInfo(NetInfo netInfo)
        {
            if (netInfo == null || netInfo.m_class == null || netInfo.m_lanes == null) return;

            processedNetInfos.Add(netInfo);

            var subService = netInfo.m_class.m_subService;
            bool isTrainOrMetro = (subService == ItemClass.SubService.PublicTransportTrain ||
                                   subService == ItemClass.SubService.PublicTransportMetro);

            if (!isTrainOrMetro) return;

            EnsureNetInfoRegistered(netInfo);

            bool anyMetroLane = false;
            for (int i = 0; i < netInfo.m_lanes.Length; i++)
            {
                NetInfo.Lane lane = netInfo.m_lanes[i];
                if (lane == null) continue;

                bool hasMetro = (lane.m_vehicleType & VehicleInfo.VehicleType.Metro) != 0 ||
                                (lane.m_stopType & VehicleInfo.VehicleType.Metro) != 0;
                bool hasTrain = (lane.m_vehicleType & VehicleInfo.VehicleType.Train) != 0 ||
                                (lane.m_stopType & VehicleInfo.VehicleType.Train) != 0;

                if (hasMetro)
                {
                    anyMetroLane = true;

                    if ((lane.m_vehicleType & VehicleInfo.VehicleType.Metro) != 0)
                    {
                        lane.m_vehicleType |= VehicleInfo.VehicleType.Train;
                        lane.m_vehicleCategoryPart1 |= VehicleInfo.VehicleCategoryPart1.PassengerTrain;
                    }

                    if ((lane.m_stopType & VehicleInfo.VehicleType.Metro) != 0)
                    {
                        lane.m_stopType |= VehicleInfo.VehicleType.Train;
                    }

                    if (Math.Abs(Math.Abs(lane.m_position) - 2.0f) < 0.35f)
                    {
                        lane.m_position = lane.m_position > 0 ? 2.0f : -2.0f;
                    }
                }

                if (lane.m_stopType != VehicleInfo.VehicleType.None && (hasMetro || hasTrain))
                {
                    lane.m_vehicleType |= VehicleInfo.VehicleType.Train | VehicleInfo.VehicleType.Metro;
                    lane.m_stopType |= VehicleInfo.VehicleType.Train | VehicleInfo.VehicleType.Metro;
                    lane.m_vehicleCategoryPart1 |= VehicleInfo.VehicleCategoryPart1.PassengerTrain;
                }
            }

            if (anyMetroLane || subService == ItemClass.SubService.PublicTransportMetro)
            {
                netInfo.m_vehicleTypes |= VehicleInfo.VehicleType.Train;
            }

            bool isStationTrack = (netInfo.m_connectGroup & (NetInfo.ConnectGroup.TrainStation | NetInfo.ConnectGroup.MetroStation)) != 0;
            if (!isStationTrack && netInfo.m_connectGroup != NetInfo.ConnectGroup.None)
            {
                netInfo.m_connectGroup |=
                    NetInfo.ConnectGroup.SingleTrain |
                    NetInfo.ConnectGroup.DoubleTrain |
                    NetInfo.ConnectGroup.SingleMetro |
                    NetInfo.ConnectGroup.DoubleMetro;
            }
        }

        public static bool ApplyToStationAI(TransportStationAI stationAI, TransportInfo trainInfo)
        {
            if (stationAI == null || stationAI.m_transportInfo == null || trainInfo == null) return false;

            if (stationAI.m_transportInfo.m_transportType == TransportInfo.TransportType.Metro &&
                stationAI.m_secondaryTransportInfo == null)
            {
                stationAI.m_secondaryTransportInfo = trainInfo;
                if (stationAI.m_maxVehicleCount2 == 0)
                {
                    stationAI.m_maxVehicleCount2 = stationAI.m_maxVehicleCount;
                }
                return true;
            }
            return false;
        }
    }

    public class ThroughServiceLoader : LoadingExtensionBase
    {
        public static bool NeedsPostLoadRefresh = false;
        public static int TicksAfterLoad = 0;

        public override void OnLevelLoaded(LoadMode mode)
        {
            base.OnLevelLoaded(mode);
            if (mode != LoadMode.LoadGame && mode != LoadMode.NewGame && mode != LoadMode.NewGameFromScenario) return;

            Patcher.PatchDynamicNetAIMethods();
            ThroughHelper.ApplyToAllPrefabs();
            NeedsPostLoadRefresh = true;
            TicksAfterLoad = 0;
        }
    }

    public class ThroughServiceThreading : ThreadingExtensionBase
    {
        public override void OnAfterSimulationTick()
        {
            if (!ThroughServiceLoader.NeedsPostLoadRefresh) return;

            ThroughServiceLoader.TicksAfterLoad++;

            if (ThroughServiceLoader.TicksAfterLoad == 1)
            {
                ThroughHelper.ApplyToAllPrefabs();

                NetManager netManager = NetManager.instance;
                for (ushort i = 1; i < NetManager.MAX_SEGMENT_COUNT; i++)
                {
                    if ((netManager.m_segments.m_buffer[i].m_flags & NetSegment.Flags.Created) == NetSegment.Flags.None) continue;

                    NetInfo info = netManager.m_segments.m_buffer[i].Info;
                    if (info != null && info.m_class != null &&
                        (info.m_class.m_subService == ItemClass.SubService.PublicTransportMetro ||
                         info.m_class.m_subService == ItemClass.SubService.PublicTransportTrain))
                    {
                        netManager.UpdateSegment(i);
                    }
                }

                for (ushort i = 1; i < NetManager.MAX_NODE_COUNT; i++)
                {
                    if ((netManager.m_nodes.m_buffer[i].m_flags & NetNode.Flags.Created) == NetNode.Flags.None) continue;

                    for (int s = 0; s < 8; s++)
                    {
                        ushort segID = netManager.m_nodes.m_buffer[i].GetSegment(s);
                        if (segID == 0) continue;

                        NetInfo segInfo = netManager.m_segments.m_buffer[segID].Info;
                        if (segInfo != null && segInfo.m_class != null &&
                            (segInfo.m_class.m_subService == ItemClass.SubService.PublicTransportMetro ||
                             segInfo.m_class.m_subService == ItemClass.SubService.PublicTransportTrain))
                        {
                            netManager.UpdateNode(i);
                            break;
                        }
                    }
                }
            }
            else if (ThroughServiceLoader.TicksAfterLoad == 3)
            {
                TransportManager transportManager = TransportManager.instance;
                for (ushort i = 1; i < TransportManager.MAX_LINE_COUNT; i++)
                {
                    if ((transportManager.m_lines.m_buffer[i].m_flags & TransportLine.Flags.Created) != TransportLine.Flags.None)
                    {
                        transportManager.UpdateLine(i);
                    }
                }

                ThroughServiceLoader.NeedsPostLoadRefresh = false;
                Debug.Log("[MetroTrainThroughMod] Post-load network and transport lines refreshed.");
            }
        }
    }
}