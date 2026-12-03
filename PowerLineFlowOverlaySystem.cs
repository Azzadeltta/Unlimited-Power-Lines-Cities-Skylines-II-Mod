using System;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace UnlimitedPowerLines
{
    /// <summary>
    /// Redraws the flow animation of high-voltage lines in the electricity overlay so that it
    /// is proportional to the city's power production instead of the line's capacity.
    /// </summary>
    /// <remarks>
    /// The game's NetColorSystem.LaneColorJob fills 16 flow samples (SubFlow) along every
    /// utility lane as 127 * flow / capacity. This system runs right after it and recomputes
    /// those samples for high-voltage lanes with a different divisor (see FlowDisplayPolicy).
    ///
    /// FillEdgeSamples, AddTempFlow and FillNodeSamples are ports of the game's
    /// LaneColorJob.FillEdgeFlow, AddTempFlow and FillNodeFlow for electricity
    /// (checked against game 1.6.4f1 and 1.7.0f1, where that code is identical). Only display
    /// data is written: SubFlow and LaneColor.
    /// </remarks>
    public partial class PowerLineFlowOverlaySystem : GameSystemBase
    {
        /// <summary>Flow samples the game keeps along one lane.</summary>
        private const int kSampleCount = 16;

        private ElectricityStatisticsSystem m_StatisticsSystem;
        private ElectricityFlowSystem m_FlowSystem;

        private EntityQuery m_InfomodeQuery;
        private EntityQuery m_LaneQuery;

        private ComponentTypeHandle<LaneColor> m_LaneColorType;
        private ComponentTypeHandle<PrefabRef> m_PrefabRefType;
        private ComponentTypeHandle<EdgeMapping> m_EdgeMappingType;
        private ComponentTypeHandle<Curve> m_CurveType;
        private BufferTypeHandle<SubFlow> m_SubFlowType;

        private ComponentLookup<UtilityLaneData> m_UtilityLaneData;
        private ComponentLookup<Edge> m_EdgeData;
        private ComponentLookup<Building> m_BuildingData;
        private ComponentLookup<ElectricityNodeConnection> m_NodeConnectionData;
        private ComponentLookup<ElectricityFlowEdge> m_FlowEdgeData;
        private ComponentLookup<ElectricityBuildingConnection> m_BuildingConnectionData;
        private ComponentLookup<ElectricityConsumer> m_ConsumerData;
        private BufferLookup<ConnectedFlowEdge> m_ConnectedFlowEdges;
        private BufferLookup<ConnectedNode> m_ConnectedNodes;
        private BufferLookup<ConnectedBuilding> m_ConnectedBuildings;

        /// <summary>Flow joining or leaving at each sample position. Reused; main thread only.</summary>
        private readonly long[] m_TempFlows = new long[kSampleCount];

        private Entity m_SinkNode;
        private long m_ReferenceFlow;
        private int m_RedrawnLanes;
        private bool m_Logged;

        protected override void OnCreate()
        {
            base.OnCreate();

            m_StatisticsSystem = World.GetOrCreateSystemManaged<ElectricityStatisticsSystem>();
            m_FlowSystem = World.GetOrCreateSystemManaged<ElectricityFlowSystem>();

            m_InfomodeQuery = GetEntityQuery(
                ComponentType.ReadOnly<InfomodeActive>(),
                ComponentType.ReadOnly<InfoviewNetStatusData>());

            // Lanes being placed or moved (Temp) are left to the game, which maps them back to
            // their originals.
            m_LaneQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Game.Net.UtilityLane>(),
                    ComponentType.ReadOnly<EdgeMapping>(),
                    ComponentType.ReadOnly<Curve>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                    ComponentType.ReadWrite<LaneColor>(),
                    ComponentType.ReadWrite<SubFlow>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Temp>(),
                    ComponentType.ReadOnly<Deleted>(),
                },
            });

            // Created here, not in OnUpdate, so the system is registered as a reader or writer
            // of every type from the start and CompleteDependency covers all of them.
            m_LaneColorType = GetComponentTypeHandle<LaneColor>(false);
            m_PrefabRefType = GetComponentTypeHandle<PrefabRef>(true);
            m_EdgeMappingType = GetComponentTypeHandle<EdgeMapping>(true);
            m_CurveType = GetComponentTypeHandle<Curve>(true);
            m_SubFlowType = GetBufferTypeHandle<SubFlow>(false);

            m_UtilityLaneData = GetComponentLookup<UtilityLaneData>(true);
            m_EdgeData = GetComponentLookup<Edge>(true);
            m_BuildingData = GetComponentLookup<Building>(true);
            m_NodeConnectionData = GetComponentLookup<ElectricityNodeConnection>(true);
            m_FlowEdgeData = GetComponentLookup<ElectricityFlowEdge>(true);
            m_BuildingConnectionData = GetComponentLookup<ElectricityBuildingConnection>(true);
            m_ConsumerData = GetComponentLookup<ElectricityConsumer>(true);
            m_ConnectedFlowEdges = GetBufferLookup<ConnectedFlowEdge>(true);
            m_ConnectedNodes = GetBufferLookup<ConnectedNode>(true);
            m_ConnectedBuildings = GetBufferLookup<ConnectedBuilding>(true);

            // Nothing to do unless an overlay that colours nets by status is open.
            RequireForUpdate(m_InfomodeQuery);
        }

        protected override void OnUpdate()
        {
            // This system mirrors game logic that an update could change. If anything goes
            // wrong, switch it off and let the game draw the overlay its own way, rather than
            // failing every frame.
            try
            {
                UpdateOverlay();
            }
            catch (Exception e)
            {
                Mod.Log.Error(e, "Power line overlay failed and has been turned off. Line capacity is not affected.");
                Enabled = false;
            }
        }

        private void UpdateOverlay()
        {
            if (!TryGetHighVoltageInfomode(out byte infomodeIndex, out float tiling))
            {
                return;
            }

            // The game's overlay job wrote SubFlow and LaneColor this frame. Wait for it (and
            // for anything writing the data read below) before touching them on this thread.
            CompleteDependency();

            m_LaneColorType.Update(this);
            m_PrefabRefType.Update(this);
            m_EdgeMappingType.Update(this);
            m_CurveType.Update(this);
            m_SubFlowType.Update(this);
            m_UtilityLaneData.Update(this);
            m_EdgeData.Update(this);
            m_BuildingData.Update(this);
            m_NodeConnectionData.Update(this);
            m_FlowEdgeData.Update(this);
            m_BuildingConnectionData.Update(this);
            m_ConsumerData.Update(this);
            m_ConnectedFlowEdges.Update(this);
            m_ConnectedNodes.Update(this);
            m_ConnectedBuildings.Update(this);

            m_SinkNode = m_FlowSystem.sinkNode;

            NativeArray<ArchetypeChunk> chunks = m_LaneQuery.ToArchetypeChunkArray(Allocator.Temp);
            try
            {
                int production = m_StatisticsSystem.production;
                long busiest = production > 0 ? 0L : FindBusiestLineFlow(chunks, infomodeIndex);
                m_ReferenceFlow = FlowDisplayPolicy.GetReferenceFlow(production, busiest);

                m_RedrawnLanes = 0;
                for (int c = 0; c < chunks.Length; c++)
                {
                    UpdateChunk(chunks[c], infomodeIndex, tiling);
                }

                // Once per session, to confirm from the log that the overlay is being redrawn.
                if (!m_Logged && m_RedrawnLanes > 0)
                {
                    m_Logged = true;
                    Mod.Log.Info($"Overlay active: redrew {m_RedrawnLanes} high-voltage lanes. City production {production}, full speed at flow {m_ReferenceFlow}.");
                }
            }
            finally
            {
                chunks.Dispose();
            }
        }

        /// <summary>
        /// Finds the active "high-voltage flow" overlay mode the same way the game does: the
        /// one with the lowest priority value wins, and index 0 means not shown.
        /// </summary>
        private bool TryGetHighVoltageInfomode(out byte index, out float tiling)
        {
            index = 0;
            tiling = 0f;
            int bestPriority = int.MaxValue;

            NativeArray<InfomodeActive> actives = m_InfomodeQuery.ToComponentDataArray<InfomodeActive>(Allocator.Temp);
            NativeArray<InfoviewNetStatusData> statuses = m_InfomodeQuery.ToComponentDataArray<InfoviewNetStatusData>(Allocator.Temp);
            try
            {
                for (int i = 0; i < statuses.Length; i++)
                {
                    if (statuses[i].m_Type == NetStatusType.HighVoltageFlow && actives[i].m_Priority < bestPriority)
                    {
                        bestPriority = actives[i].m_Priority;
                        index = (byte)actives[i].m_Index;
                        tiling = statuses[i].m_Tiling;
                    }
                }
            }
            finally
            {
                actives.Dispose();
                statuses.Dispose();
            }

            return index != 0;
        }

        /// <summary>
        /// True for lanes the game drew as high-voltage flow this frame. The colour index is
        /// checked first because it is a byte compare, and most utility lanes fail it.
        /// </summary>
        private bool IsHighVoltageFlowLane(LaneColor color, PrefabRef prefabRef, byte infomodeIndex)
        {
            return color.m_Index == infomodeIndex
                && m_UtilityLaneData.TryGetComponent(prefabRef.m_Prefab, out UtilityLaneData laneData)
                && (laneData.m_UtilityTypes & UtilityTypes.HighVoltageLine) != 0;
        }

        private void UpdateChunk(ArchetypeChunk chunk, byte infomodeIndex, float tiling)
        {
            NativeArray<LaneColor> colors = chunk.GetNativeArray(ref m_LaneColorType);
            NativeArray<PrefabRef> prefabRefs = chunk.GetNativeArray(ref m_PrefabRefType);
            NativeArray<EdgeMapping> mappings = chunk.GetNativeArray(ref m_EdgeMappingType);
            NativeArray<Curve> curves = chunk.GetNativeArray(ref m_CurveType);
            BufferAccessor<SubFlow> subFlows = chunk.GetBufferAccessor(ref m_SubFlowType);

            for (int i = 0; i < colors.Length; i++)
            {
                LaneColor color = colors[i];
                if (!IsHighVoltageFlowLane(color, prefabRefs[i], infomodeIndex))
                {
                    continue;
                }

                EdgeMapping mapping = mappings[i];
                DynamicBuffer<SubFlow> buffer = subFlows[i];

                // No parent means the game used its building-consumption path, which does not
                // depend on capacity. A buffer of another size means the game has not filled
                // this lane.
                if (mapping.m_Parent1 == Entity.Null || buffer.Length != kSampleCount)
                {
                    continue;
                }

                NativeArray<SubFlow> flows = buffer.AsNativeArray();

                if (m_EdgeData.HasComponent(mapping.m_Parent1))
                {
                    if (mapping.m_Parent2 != Entity.Null)
                    {
                        // A lane spanning two edges: half the samples come from each.
                        FillEdgeSamples(flows, 0, kSampleCount / 2, mapping.m_Parent1, mapping.m_CurveDelta1);
                        FillEdgeSamples(flows, kSampleCount / 2, kSampleCount / 2, mapping.m_Parent2, mapping.m_CurveDelta2);
                    }
                    else
                    {
                        FillEdgeSamples(flows, 0, kSampleCount, mapping.m_Parent1, mapping.m_CurveDelta1);
                    }
                }
                else
                {
                    FillNodeSamples(flows, mapping.m_Parent1, mapping.m_Parent2, mapping.m_CurveDelta1);
                }

                // The game doubles the minimum tiling when the flow reverses within one lane,
                // so both directions get drawn. Signs may differ from the game's result, so
                // this is recomputed too. The warning value (m_Value1) is left as the game set it.
                int first = flows[0].m_Value;
                int last = flows[kSampleCount - 1].m_Value;
                bool reverses = first != 0 && last != 0 && (first < 0) != (last < 0);

                int tilingValue = math.clamp(Mathf.RoundToInt(curves[i].m_Length * tiling), 1, 255);
                if (tilingValue == 1 && reverses)
                {
                    tilingValue = 2;
                }

                color.m_Value0 = (byte)tilingValue;
                colors[i] = color;
                m_RedrawnLanes++;
            }
        }

        /// <summary>Port of LaneColorJob.FillEdgeFlow for electricity.</summary>
        private void FillEdgeSamples(NativeArray<SubFlow> flows, int offset, int length, Entity edge, float2 curveMapping)
        {
            if (!m_EdgeData.TryGetComponent(edge, out Edge edgeData)
                || !TryGetFlowNode(edge, out Entity middleNode)
                || !TryGetFlowNode(edgeData.m_Start, out Entity startNode)
                || !TryGetFlowNode(edgeData.m_End, out Entity endNode)
                || !TryGetFlow(startNode, middleNode, out int startFlow)
                || !TryGetFlow(middleNode, endNode, out int endFlow))
            {
                for (int i = 0; i < length; i++)
                {
                    flows[offset + i] = default;
                }

                return;
            }

            // The lane runs against the edge direction.
            if (curveMapping.y < curveMapping.x)
            {
                int swapped = -endFlow;
                endFlow = -startFlow;
                startFlow = swapped;
            }

            for (int i = 0; i < length; i++)
            {
                m_TempFlows[i] = 0;
            }

            // Flow joining from nodes attached part-way along the edge.
            if (m_ConnectedNodes.TryGetBuffer(edge, out DynamicBuffer<ConnectedNode> connectedNodes))
            {
                for (int i = 0; i < connectedNodes.Length; i++)
                {
                    ConnectedNode connectedNode = connectedNodes[i];
                    if (TryGetFlowNode(connectedNode.m_Node, out Entity sideNode)
                        && TryGetFlow(sideNode, middleNode, out int sideFlow))
                    {
                        AddTempFlow(sideFlow, connectedNode.m_CurvePosition, length, curveMapping);
                    }
                }
            }

            // Flow leaving to buildings connected directly to the edge.
            if (TryGetFlow(middleNode, m_SinkNode, out int sinkFlow)
                && m_ConnectedBuildings.TryGetBuffer(edge, out DynamicBuffer<ConnectedBuilding> buildings))
            {
                int totalWanted = 0;
                for (int i = 0; i < buildings.Length; i++)
                {
                    totalWanted += GetWantedConsumption(buildings[i].m_Building);
                }

                for (int i = 0; i < buildings.Length; i++)
                {
                    Entity building = buildings[i].m_Building;
                    int consumed = FlowUtils.ConsumeFromTotal(GetWantedConsumption(building), ref sinkFlow, ref totalWanted);
                    AddTempFlow(-consumed, m_BuildingData[building].m_CurvePosition, length, curveMapping);
                }
            }

            long running = startFlow;
            for (int i = 0; i < length; i++)
            {
                running += m_TempFlows[i];
                flows[offset + i] = ToSubFlow(running);
            }

            // When the lane reaches the end of the edge, the last sample shows the outgoing flow.
            if (math.cmax(curveMapping) == 1f)
            {
                flows[offset + length - 1] = ToSubFlow(endFlow);
            }
        }

        /// <summary>Port of LaneColorJob.AddTempFlow: adds a flow at its position along the lane.</summary>
        private void AddTempFlow(int flow, float curvePosition, int length, float2 curveMapping)
        {
            float range = curveMapping.y - curveMapping.x;
            if (range != 0f)
            {
                float t = (curvePosition - curveMapping.x) / range;
                if (t < 0f)
                {
                    m_TempFlows[0] += flow;
                    return;
                }

                if (t < 1f)
                {
                    int index = math.clamp(Mathf.RoundToInt(t * (length - 1)), 1, length - 1);
                    m_TempFlows[index] += flow;
                }

                return;
            }

            if (curvePosition < curveMapping.x)
            {
                m_TempFlows[0] += flow;
            }
        }

        /// <summary>
        /// Port of LaneColorJob.FillNodeFlow for electricity: a lane inside a junction shows
        /// one value, the flow between the node and the edge it leads to.
        /// </summary>
        private void FillNodeSamples(NativeArray<SubFlow> flows, Entity node, Entity edge, float2 curveMapping)
        {
            long flow = 0;
            if (TryGetFlowNode(node, out Entity nodeFlowNode) && TryGetFlowNode(edge, out Entity edgeFlowNode))
            {
                if (TryGetFlow(nodeFlowNode, edgeFlowNode, out int forward))
                {
                    flow = forward;
                }
                else if (TryGetFlow(edgeFlowNode, nodeFlowNode, out int backward))
                {
                    flow = -(long)backward;
                }
            }

            if (curveMapping.y < curveMapping.x)
            {
                flow = -flow;
            }

            SubFlow value = ToSubFlow(flow);
            for (int i = 0; i < flows.Length; i++)
            {
                flows[i] = value;
            }
        }

        /// <summary>
        /// Largest flow on any high-voltage line. Only needed when the city produces nothing
        /// itself and the display reference has to come from the lines.
        /// </summary>
        private long FindBusiestLineFlow(NativeArray<ArchetypeChunk> chunks, byte infomodeIndex)
        {
            long busiest = 0;
            for (int c = 0; c < chunks.Length; c++)
            {
                NativeArray<LaneColor> colors = chunks[c].GetNativeArray(ref m_LaneColorType);
                NativeArray<PrefabRef> prefabRefs = chunks[c].GetNativeArray(ref m_PrefabRefType);
                NativeArray<EdgeMapping> mappings = chunks[c].GetNativeArray(ref m_EdgeMappingType);

                for (int i = 0; i < colors.Length; i++)
                {
                    Entity edge = mappings[i].m_Parent1;
                    if (IsHighVoltageFlowLane(colors[i], prefabRefs[i], infomodeIndex)
                        && m_EdgeData.TryGetComponent(edge, out Edge edgeData)
                        && TryGetFlowNode(edge, out Entity middleNode)
                        && TryGetFlowNode(edgeData.m_Start, out Entity startNode)
                        && TryGetFlow(startNode, middleNode, out int flow))
                    {
                        busiest = math.max(busiest, math.abs((long)flow));
                    }
                }
            }

            return busiest;
        }

        private SubFlow ToSubFlow(long flow)
        {
            return new SubFlow { m_Value = FlowDisplayPolicy.ToDisplayValue(flow, m_ReferenceFlow) };
        }

        /// <summary>The electricity graph node that stands for a net node or edge.</summary>
        private bool TryGetFlowNode(Entity entity, out Entity flowNode)
        {
            if (m_NodeConnectionData.TryGetComponent(entity, out ElectricityNodeConnection connection))
            {
                flowNode = connection.m_ElectricityNode;
                return true;
            }

            flowNode = Entity.Null;
            return false;
        }

        /// <summary>Flow on the graph edge that runs from one node to another, in that direction.</summary>
        private bool TryGetFlow(Entity startNode, Entity endNode, out int flow)
        {
            if (ElectricityGraphUtils.TryGetFlowEdge(startNode, endNode, ref m_ConnectedFlowEdges, ref m_FlowEdgeData, out ElectricityFlowEdge edge))
            {
                flow = edge.m_Flow;
                return true;
            }

            flow = 0;
            return false;
        }

        /// <summary>Port of LaneColorJob.ElectricityFlow.GetConsumption (wanted amount only).</summary>
        private int GetWantedConsumption(Entity building)
        {
            if (m_ConsumerData.TryGetComponent(building, out ElectricityConsumer consumer)
                && !m_BuildingConnectionData.HasComponent(building))
            {
                return consumer.m_WantedConsumption;
            }

            return 0;
        }
    }
}
