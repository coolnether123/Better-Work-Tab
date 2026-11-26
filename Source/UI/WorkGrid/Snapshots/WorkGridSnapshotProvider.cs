using System;
using System.Collections.Generic;
using System.Diagnostics;
using Better_Work_Tab.Features.Application;
using Better_Work_Tab.Features.RaisedPriorityMaximum;
using Better_Work_Tab.Features.WorkGiverReassignments;
using Better_Work_Tab.ModSupport.Mods.FluffyWorkTab;
using Better_Work_Tab.PawnOrganizer;
using Better_Work_Tab.PawnOrganizer.API;
using Better_Work_Tab.UI.WorkGiverReassignments;
using Better_Work_Tab.UI.WorkGrid.Commands;
using Better_Work_Tab.UI.WorkGrid.Contracts;
using Better_Work_Tab.UI.WorkGrid.Diagnostics;
using Better_Work_Tab.UI.WorkGrid.Invalidation;
using Better_Work_Tab.UI.WorkGrid.Compatibility;
using Better_Work_Tab.UI.WorkGrid.Projection;
using Better_Work_Tab.UI.WorkGrid.Rendering;
using Better_Work_Tab.UI.Settings;
using RimWorld;
using Spine.Api;
using Better_Work_Tab.Foundation;
using Better_Work_Tab.ModSupport.Mods.SleekWorkPriorities;
using Spine.Collections;
using UnityEngine;
using Verse;

namespace Better_Work_Tab.UI.WorkGrid.Snapshots
{
    /// <summary>Builds and owns immutable presentation snapshots without retaining domain objects.</summary>
    internal sealed class WorkGridSnapshotProvider
    {
        private static WorkGridSnapshotProvider _active;
        private readonly ContiguousBuffer<WorkGridRowEntry> _rows = new ContiguousBuffer<WorkGridRowEntry>(64);
        private readonly ContiguousBuffer<WorkGridColumnEntry> _columns = new ContiguousBuffer<WorkGridColumnEntry>(32);
        private readonly ContiguousBuffer<WorkCellVisualState> _cells = new ContiguousBuffer<WorkCellVisualState>(512);
        private readonly ContiguousBuffer<int> _cellIndexes = new ContiguousBuffer<int>(2048);
        private readonly ContiguousBuffer<WorkGridPreparedRowSpan> _preparedRows =
            new ContiguousBuffer<WorkGridPreparedRowSpan>(64);
        private readonly ContiguousBuffer<PreparedPawnLabelPresentation> _pawnLabels =
            new ContiguousBuffer<PreparedPawnLabelPresentation>(64);
        private readonly Dictionary<int, PreparedPawnLabelPresentation> _reusablePawnLabels =
            new Dictionary<int, PreparedPawnLabelPresentation>(64);
        private readonly SnapshotSlot<WorkGridSnapshot> _slot = new SnapshotSlot<WorkGridSnapshot>();
        private readonly Dictionary<ushort, int> _bestPawnIds = new Dictionary<ushort, int>();
        private readonly HashSet<int> _snapshotPawnIds = new HashSet<int>();
        private readonly Dictionary<int, int> _pawnDynamicVersions = new Dictionary<int, int>();
        private int _skillRevision;
        private IWorkTabLayoutController _layout;
        private int _layoutSignature;
        private bool _hasLayoutSignature;
        private WorkGridRevisionSet _revisions;
        private long _snapshotRevision;
        private long _topologyRevision;
        private int _pawnLabelPresentationMode;
        private PawnColumnWorker_Label _labelWorker;
        private int _labelWorkerLayoutRevision = int.MinValue;
        private int _preparedCapacityBytes;
        private WorkTabEffectiveStateRevision _effectiveStateRevision;
        private bool _hasEffectiveStateRevision;
        private WorkGridIndexRange _preparedRowRange;

        internal WorkGridSnapshotProvider()
        {
            _active = this;
            WorkTabEffectiveStateRuntime.RegisterPreviewCacheClearer(ClearActive);
        }

        internal static void ClearActive()
        {
            _active?.Clear();
        }

        internal static bool IsActiveEffectiveStateCurrent()
        {
            return _active == null ||
                   (_active._hasEffectiveStateRevision &&
                    _active._effectiveStateRevision == WorkTabEffectiveStateRuntime.CurrentRevision);
        }

        internal WorkGridSnapshot Current => _slot.Current;

        internal WorkGridSnapshot Prepare(
            IWorkTabLayoutController layout,
            PawnTable table,
            WorkTabInvalidationVersion versions,
            Rect windowRect)
        {
            WorkTabEffectiveStateRevision effectiveStateRevision =
                WorkTabEffectiveStateRuntime.BeginRenderPass();
            if (layout == null || table == null || layout.GeometrySnapshot == null)
            {
                return null;
            }

            // External priority stores do not expose a safe content revision
            // for this snapshot. Keep the native/Harmony path authoritative
            // instead of retaining a potentially stale optimized frame.
            if (PriorityAuthorityBroker.ExternalWorkTabHasPriorityAuthority)
            {
                Clear();
                return null;
            }

            WorkGridRevisionSet current = versions.CategoryRevisions;
            WorkGridGeometrySnapshot geometry = layout.GeometrySnapshot;
            // The body scroll view lies between BodyTop and the window bottom.
            // Include the body cull margin and keep another margin for scrolling.
            Rect bodyBounds = Rect.MinMaxRect(windowRect.xMin, geometry.BodyTop,
                windowRect.xMax, Mathf.Max(geometry.BodyTop, windowRect.yMax));
            float scrollY = table.scrollPosition.y;
            WorkGridIndexRange visibleRows = geometry.GetVisibleRowRange(
                bodyBounds, scrollY, WorkTabBodyRenderer.RowCullBuffer);
            bool preparedRowsCoverViewport =
                visibleRows.Count == 0 ||
                (visibleRows.Start >= _preparedRowRange.Start &&
                 visibleRows.EndExclusive <= _preparedRowRange.EndExclusive);
            PawnColumnWorker_Label labelWorker = ReferenceEquals(_layout, layout) &&
                _labelWorkerLayoutRevision == layout.LayoutRevision
                    ? _labelWorker
                    : FindExactLabelWorker(layout.Columns);
            // Pawn label content is owned by the PawnLabel revision. This is
            // deliberately O(1): walking every pawn here made an otherwise
            // retained Repaint pay the full label-source scan every pass.
            int pawnLabelPresentationMode = PreparedPawnLabelCapture.ComputePresentationModeSignature(
                labelWorker);
            bool effectiveStateCurrent = _hasEffectiveStateRevision &&
                _effectiveStateRevision == effectiveStateRevision;
            if (ReferenceEquals(_layout, layout) &&
                HasMatchingCurrentLayoutRevision(layout) &&
                preparedRowsCoverViewport &&
                _pawnLabelPresentationMode == pawnLabelPresentationMode &&
                effectiveStateCurrent &&
                EqualConsumedRevisions(_revisions, current))
            {
                return _slot.Current;
            }

            int layoutSignature = ComputeLayoutSignature(layout);
            var timer = Stopwatch.StartNew();
            if (preparedRowsCoverViewport &&
                _pawnLabelPresentationMode == pawnLabelPresentationMode &&
                CanApplySparsePriorityUpdate(
                    layout,
                    current,
                    effectiveStateRevision,
                    layoutSignature,
                    versions.PriorityDirtyKeys) &&
                TryApplySparsePriorityUpdate(
                    layout,
                    current,
                    effectiveStateRevision,
                    versions.PriorityDirtyKeys,
                    out int updatedCellCount))
            {
                timer.Stop();
                WorkTabInvalidationHub.ClearConsumedPriorityKeys();
                WorkGridSnapshot incrementalSnapshot = _slot.Current;
                WorkGridRendererDiagnostics.RecordSnapshotBuild(
                    _snapshotRevision,
                    timer.ElapsedTicks,
                    _preparedCapacityBytes,
                    versions.PriorityDirtyCount,
                    layout.GeometrySnapshot.RetainedCapacityBytes,
                    incremental: true,
                    updatedCellCount: updatedCellCount);
                return incrementalSnapshot;
            }

            if (HasMatchingCurrentLayoutRevision(layout) &&
                preparedRowsCoverViewport &&
                _hasLayoutSignature &&
                _layoutSignature == layoutSignature &&
                _pawnLabelPresentationMode == pawnLabelPresentationMode &&
                effectiveStateCurrent &&
                EqualConsumedRevisions(_revisions, current))
            {
                return _slot.Current;
            }

            timer.Restart();
            Build(
                layout,
                table,
                current,
                layoutSignature,
                effectiveStateRevision,
                versions.PriorityDirtyKeys,
                labelWorker,
                pawnLabelPresentationMode,
                geometry.GetVisibleRowRange(bodyBounds, scrollY, 2f * WorkTabBodyRenderer.RowCullBuffer));
            timer.Stop();
            WorkTabInvalidationHub.ClearConsumedPriorityKeys();
            WorkGridSnapshot snapshot = _slot.Current;
            WorkGridRendererDiagnostics.RecordSnapshotBuild(
                _snapshotRevision,
                timer.ElapsedTicks,
                _preparedCapacityBytes,
                versions.PriorityDirtyCount,
                layout.GeometrySnapshot.RetainedCapacityBytes,
                incremental: false,
                updatedCellCount: snapshot.Cells.Count);
            return snapshot;
        }

        private bool CanApplySparsePriorityUpdate(
            IWorkTabLayoutController layout,
            WorkGridRevisionSet current,
            WorkTabEffectiveStateRevision effectiveStateRevision,
            int layoutSignature,
            IReadOnlyList<WorkGridPriorityKey> dirtyKeys)
        {
            return HasMatchingCurrentLayoutRevision(layout) &&
                   IsSparseParentPriorityRevisionTransition(
                       _effectiveStateRevision,
                       effectiveStateRevision) &&
                   ReferenceEquals(_layout, layout) &&
                   _hasLayoutSignature &&
                   _layoutSignature == layoutSignature &&
                   dirtyKeys != null &&
                   dirtyKeys.Count > 0 &&
                   _revisions.Priority != current.Priority &&
                   EqualNonPriorityConsumedRevisions(_revisions, current);
        }

        /// <summary>
        /// A parent-priority target can be replaced in place only when the effective
        /// provider has stayed the same and the preview changed its draft
        /// revision alone. Every other revision-vector lane can affect cells
        /// beyond the explicitly dirtied parent-priority target.
        /// </summary>
        private static bool IsSparseParentPriorityRevisionTransition(
            WorkTabEffectiveStateRevision previous,
            WorkTabEffectiveStateRevision current)
        {
            if (previous.IsLive || current.IsLive)
            {
                return previous.IsLive && current.IsLive;
            }

            if (!previous.IsPreview ||
                !current.IsPreview ||
                !StringComparer.Ordinal.Equals(previous.ProviderId, current.ProviderId))
            {
                return false;
            }

            WorkTabEffectiveStateRevisionVector before = previous.RevisionVector;
            WorkTabEffectiveStateRevisionVector after = current.RevisionVector;
            return before.ProviderGeneration == after.ProviderGeneration &&
                   before.SourceRevision == after.SourceRevision &&
                   before.SessionRevision != after.SessionRevision &&
                   before.PersistenceRevision == after.PersistenceRevision &&
                   before.AuthorityRevision == after.AuthorityRevision &&
                   before.ScheduleRevision == after.ScheduleRevision &&
                   before.SpecificRevision == after.SpecificRevision &&
                   before.SettingsRevision == after.SettingsRevision &&
                   before.MembershipRevision == after.MembershipRevision;
        }

        private bool TryApplySparsePriorityUpdate(
            IWorkTabLayoutController layout,
            WorkGridRevisionSet revisions,
            WorkTabEffectiveStateRevision effectiveStateRevision,
            IReadOnlyList<WorkGridPriorityKey> dirtyKeys,
            out int updatedCellCount)
        {
            updatedCellCount = 0;
            // Sparse replacement needs an existing cell topology. An absent or
            // empty baseline is owned by the full snapshot build below.
            WorkGridSnapshot previous = _slot.Current;
            if (previous == null || previous.Cells.Count == 0)
            {
                return false;
            }

            var dirty = new HashSet<WorkGridPriorityKey>(dirtyKeys);
            IReadOnlyList<WorkTabLayoutColumn> columns = layout.Columns;
            Dictionary<int, int> rowIndexByPawnId = BuildSparseRowIndex(previous);
            var replacements = new Dictionary<int, WorkCellVisualState>();
            var preparedRowReplacements = new Dictionary<int, WorkGridPreparedRowSpan>();
            uint cellRevision = unchecked((uint)(_snapshotRevision + 1));
            if (!TryBuildSparseReplacements(
                    previous,
                    layout.Rows,
                    columns,
                    dirty,
                    rowIndexByPawnId,
                    cellRevision,
                    replacements,
                    preparedRowReplacements,
                    out updatedCellCount))
            {
                return false;
            }

            // All validation and replacement construction completes before this
            // phase, so readers never observe a half-updated snapshot.
            PublishSparsePriorityUpdate(
                previous,
                layout,
                revisions,
                effectiveStateRevision,
                replacements,
                preparedRowReplacements);
            return true;
        }

        /// <summary>
        /// A cached snapshot is reusable only when its presentation revision is
        /// the revision published by both the layout and its finished geometry.
        /// Keep this gate shared by the clean, sparse, and topology-signature
        /// paths so none can replay a snapshot across a geometry rebuild.
        /// </summary>
        private bool HasMatchingCurrentLayoutRevision(IWorkTabLayoutController layout)
        {
            WorkGridSnapshot snapshot = _slot.Current;
            return snapshot != null &&
                   snapshot.LayoutRevision == layout.LayoutRevision &&
                   layout.GeometrySnapshot.Revision == layout.LayoutRevision;
        }

        private static Dictionary<int, int> BuildSparseRowIndex(WorkGridSnapshot previous)
        {
            var rowIndexByPawnId = new Dictionary<int, int>();
            for (int rowIndex = 0; rowIndex < previous.Rows.Count; rowIndex++)
            {
                int pawnId = previous.Rows[rowIndex].PawnId;
                if (pawnId >= 0)
                {
                    rowIndexByPawnId[pawnId] = rowIndex;
                }
            }

            return rowIndexByPawnId;
        }

        private bool TryBuildSparseReplacements(
            WorkGridSnapshot previous,
            IReadOnlyList<WorkTabLayoutRow> rows,
            IReadOnlyList<WorkTabLayoutColumn> columns,
            HashSet<WorkGridPriorityKey> dirty,
            Dictionary<int, int> rowIndexByPawnId,
            uint cellRevision,
            Dictionary<int, WorkCellVisualState> replacements,
            Dictionary<int, WorkGridPreparedRowSpan> preparedRowReplacements,
            out int updatedCellCount)
        {
            updatedCellCount = 0;
            foreach (WorkGridPriorityKey dirtyKey in dirty)
            {
                if (!rowIndexByPawnId.TryGetValue(dirtyKey.PawnId, out int rowIndex) ||
                    rowIndex < 0 ||
                    rowIndex >= rows.Count ||
                    rowIndex >= previous.PreparedRows.Count)
                {
                    return false;
                }

                Pawn pawn = rows[rowIndex].Pawn;
                if (pawn?.thingIDNumber != dirtyKey.PawnId)
                {
                    return false;
                }

                WorkGridPreparedRowSpan span = previous.PreparedRows[rowIndex];
                if (span.FirstCellIndex < 0 ||
                    span.CellCount < 0 ||
                    span.FirstCellIndex > previous.Cells.Count - span.CellCount)
                {
                    return false;
                }
                int lastCellIndex = span.FirstCellIndex + span.CellCount;

                bool rowChanged = false;
                for (int cellIndex = span.FirstCellIndex; cellIndex < lastCellIndex; cellIndex++)
                {
                    WorkCellVisualState cell = previous.Cells[cellIndex];
                    if (cell.WorkTypeId != dirtyKey.WorkTypeId)
                    {
                        continue;
                    }

                    if (cell.ColumnIndex >= columns.Count ||
                        cell.ColumnIndex >= previous.Columns.Count)
                    {
                        // The prepared snapshot owns this topology. A missing
                        // column means its layout contract changed without a full
                        // rebuild, so sparse publication is no longer safe.
                        return false;
                    }

                    WorkGridColumnEntry snapshotColumn = previous.Columns[cell.ColumnIndex];
                    if (snapshotColumn.WorkerKind != WorkGridColumnWorkerKind.WorkPriority &&
                        snapshotColumn.WorkerKind != WorkGridColumnWorkerKind.SubWorkPriority)
                    {
                        continue;
                    }

                    WorkTabLayoutColumn column = columns[cell.ColumnIndex];
                    TryResolveSubWorkColumn(
                        column,
                        out WorkGiver subWorkGiver,
                        out WorkTypeDef subWorkParent);
                    WorkTypeDef workType = subWorkParent ?? column.Column?.workType;
                    if (workType?.shortHash != cell.WorkTypeId ||
                        (subWorkGiver?.def?.shortHash ?? 0) != snapshotColumn.WorkGiverId)
                    {
                        return false;
                    }

                    WorkTypeDef parentVisualWorkType = subWorkGiver == null ||
                        !snapshotColumn.IsExpandBesideChild
                            ? column.Column?.workType
                            : null;
                    int bestPawnId = parentVisualWorkType != null &&
                        _bestPawnIds.TryGetValue(
                            parentVisualWorkType.shortHash,
                            out int resolvedBestPawnId)
                            ? resolvedBestPawnId
                            : -1;

                    replacements[cellIndex] = BuildCell(
                        pawn,
                        workType,
                        parentVisualWorkType,
                        subWorkGiver,
                        cell.ColumnIndex,
                        bestPawnId);
                    updatedCellCount++;
                    rowChanged = true;
                }

                if (rowChanged)
                {
                    preparedRowReplacements[rowIndex] =
                        previous.PreparedRows[rowIndex].WithRevision(cellRevision);
                }
            }

            return true;
        }

        private void PublishSparsePriorityUpdate(
            WorkGridSnapshot previous,
            IWorkTabLayoutController layout,
            WorkGridRevisionSet revisions,
            WorkTabEffectiveStateRevision effectiveStateRevision,
            Dictionary<int, WorkCellVisualState> replacements,
            Dictionary<int, WorkGridPreparedRowSpan> preparedRowReplacements)
        {
            _revisions = revisions;
            _effectiveStateRevision = effectiveStateRevision;
            _hasEffectiveStateRevision = true;
            _snapshotRevision++;
            WorkGridSnapshot snapshot = new WorkGridSnapshot(
                previous.TopologyRevision,
                layout.LayoutRevision,
                previous.Rows,
                previous.Columns,
                previous.Cells.WithReplacements(replacements),
                previous.CellIndexes,
                previous.PreparedRows.WithReplacements(preparedRowReplacements),
                previous.PawnLabels,
                CaptureRetainedVisualKey(
                    revisions,
                    WorkPrioritySystem.GetMaxPriority()));
            _slot.Publish(snapshot);
        }

        internal void Clear()
        {
            _slot.Clear();
            _rows.Clear();
            _columns.Clear();
            _cells.Clear();
            _cellIndexes.Clear();
            _preparedRows.Clear();
            _pawnLabels.Clear();
            _reusablePawnLabels.Clear();
            _bestPawnIds.Clear();
            _snapshotPawnIds.Clear();
            _pawnDynamicVersions.Clear();
            _skillRevision = 0;
            _layout = null;
            _layoutSignature = 0;
            _hasLayoutSignature = false;
            _revisions = default;
            _effectiveStateRevision = default;
            _hasEffectiveStateRevision = false;
            _pawnLabelPresentationMode = 0;
            _labelWorker = null;
            _labelWorkerLayoutRevision = int.MinValue;
            _preparedCapacityBytes = 0;
            _preparedRowRange = default;
            WorkGridRendererDiagnostics.RecordSnapshotCleared();
        }

        private void Build(
            IWorkTabLayoutController layout,
            PawnTable table,
            WorkGridRevisionSet revisions,
            int layoutSignature,
            WorkTabEffectiveStateRevision effectiveStateRevision,
            IReadOnlyList<WorkGridPriorityKey> priorityDirtyKeys,
            PawnColumnWorker_Label labelWorker,
            int pawnLabelPresentationMode,
            WorkGridIndexRange preparedRowRange)
        {
            WorkGridSnapshot previous = _slot.Current;
            bool canReuseRosterCells = CanReuseRosterCellVisuals(
                previous,
                table,
                revisions);
            _rows.Clear();
            _columns.Clear();
            _cells.Clear();
            _cellIndexes.Clear();
            _preparedRows.Clear();
            _pawnLabels.Clear();

            IReadOnlyList<WorkTabLayoutRow> layoutRows = layout.Rows;
            BuildRows(layoutRows);

            IReadOnlyList<WorkTabLayoutColumn> layoutColumns = layout.Columns;
            bool canSnapshotVanillaPriorityCells =
                      WorkGridVanillaCompatibilityPolicy.CanSnapshotVanillaPriorityCells() &&
                      !PriorityAuthorityBroker.ExternalWorkTabHasPriorityAuthority;
            BuildColumns(
                layoutColumns,
                canSnapshotVanillaPriorityCells,
                out Dictionary<ushort, PawnColumnWorker_WorkPriority> priorityWorkers,
                out Dictionary<ushort, WorkTypeDef> priorityWorkTypes,
                out var cellColumns);

            bool sameSnapshotColumns = canReuseRosterCells &&
                HaveSameSnapshotColumns(previous, _columns);
            bool prioritiesCompatibleWithAddition =
                _revisions.Priority == revisions.Priority ||
                PriorityChangesOnlyAffectNewPawns(priorityDirtyKeys);
            List<Pawn> addedPawns = sameSnapshotColumns && prioritiesCompatibleWithAddition
                ? FindPureRosterAdditions(table)
                : null;
            Dictionary<ushort, int> bestPawnIds = ResolveBestPawnIds(
                table,
                priorityWorkers,
                priorityWorkTypes,
                addedPawns);

            uint cellRevision = unchecked((uint)(_snapshotRevision + 1));
            BuildCells(
                layoutRows,
                cellColumns,
                sameSnapshotColumns,
                previous,
                bestPawnIds,
                preparedRowRange);

            BuildCellIndexes();
            BuildPawnLabels(
                layoutRows,
                layoutColumns,
                layout.GeometrySnapshot,
                labelWorker,
                previous,
                preparedRowRange,
                new PreparedPawnLabelMetricKey(
                    Mathf.RoundToInt(Prefs.UIScale * 1000f),
                    revisions.SettingsThemeLanguageScale));
            BuildPreparedRowSpans(cellRevision);
            PublishSnapshot(
                layout,
                table,
                revisions,
                layoutSignature,
                effectiveStateRevision,
                labelWorker,
                pawnLabelPresentationMode,
                bestPawnIds);
            _preparedRowRange = preparedRowRange;
        }

        private Dictionary<ushort, int> ResolveBestPawnIds(
            PawnTable table,
            Dictionary<ushort, PawnColumnWorker_WorkPriority> priorityWorkers,
            Dictionary<ushort, WorkTypeDef> priorityWorkTypes,
            List<Pawn> addedPawns)
        {
            var bestPawnIds = new Dictionary<ushort, int>();
            foreach (KeyValuePair<ushort, PawnColumnWorker_WorkPriority> entry in priorityWorkers)
            {
                WorkTypeDef workType = priorityWorkTypes[entry.Key];
                if (addedPawns != null &&
                    _bestPawnIds.TryGetValue(entry.Key, out int previousBestPawnId) &&
                    TryFindBestPawnIdAfterAdditions(
                        table,
                        workType,
                        entry.Value,
                        previousBestPawnId,
                        addedPawns,
                        out int incrementalBestPawnId))
                {
                    bestPawnIds[entry.Key] = incrementalBestPawnId;
                }
                else
                {
                    bestPawnIds[entry.Key] = FindBestPawnId(table, workType, entry.Value);
                }
            }
            return bestPawnIds;
        }

        private void BuildPawnLabels(
            IReadOnlyList<WorkTabLayoutRow> layoutRows,
            IReadOnlyList<WorkTabLayoutColumn> layoutColumns,
            WorkGridGeometrySnapshot geometry,
            PawnColumnWorker_Label labelWorker,
            WorkGridSnapshot previous,
            WorkGridIndexRange preparedRowRange,
            PreparedPawnLabelMetricKey metricKey)
        {
            bool canPreparePawnLabels = CanPrepareLabelWorker(labelWorker);
            int labelColumnIndex = FindExactLabelColumnIndex(layoutColumns, labelWorker);
            _reusablePawnLabels.Clear();
            if (previous != null)
            {
                int reusableCount = Math.Min(previous.Rows.Count, previous.PawnLabels.Count);
                for (int rowIndex = 0; rowIndex < reusableCount; rowIndex++)
                {
                    WorkGridRowEntry row = previous.Rows[rowIndex];
                    PreparedPawnLabelPresentation label = previous.PawnLabels[rowIndex];
                    if (row.Kind == WorkGridRowKind.Pawn && label.IsPrepared)
                    {
                        _reusablePawnLabels[row.PawnId] = label;
                    }
                }
            }

            for (int rowIndex = 0; rowIndex < layoutRows.Count; rowIndex++)
            {
                Pawn pawn = layoutRows[rowIndex].Pawn;
                bool hasGeometry = labelColumnIndex >= 0 &&
                    labelColumnIndex < geometry.Columns.Count &&
                    rowIndex < geometry.Rows.Count;
                if (!canPreparePawnLabels || pawn == null || !hasGeometry ||
                    rowIndex < preparedRowRange.Start || rowIndex >= preparedRowRange.EndExclusive)
                {
                    _pawnLabels.Add(default);
                    continue;
                }

                _reusablePawnLabels.TryGetValue(
                    pawn.thingIDNumber,
                    out PreparedPawnLabelPresentation previousLabel);
                _pawnLabels.Add(PreparedPawnLabelCapture.Capture(
                    labelWorker,
                    pawn,
                    geometry.Columns[labelColumnIndex].Width,
                    geometry.Rows[rowIndex].Height,
                    metricKey,
                    previousLabel));
            }
        }

        private static int FindExactLabelColumnIndex(
            IReadOnlyList<WorkTabLayoutColumn> columns,
            PawnColumnWorker_Label worker)
        {
            if (worker == null)
            {
                return -1;
            }

            for (int index = 0; index < columns.Count; index++)
            {
                if (ReferenceEquals(columns[index].Column?.Worker, worker))
                {
                    return index;
                }
            }
            return -1;
        }

        /// <summary>
        /// Commits the completed snapshot and its cache baselines together. No
        /// caller may observe the new revision before all reuse state is current.
        /// </summary>
        private void PublishSnapshot(
            IWorkTabLayoutController layout,
            PawnTable table,
            WorkGridRevisionSet revisions,
            int layoutSignature,
            WorkTabEffectiveStateRevision effectiveStateRevision,
            PawnColumnWorker_Label labelWorker,
            int pawnLabelPresentationMode,
            Dictionary<ushort, int> bestPawnIds)
        {
            _layoutSignature = layoutSignature;
            _layout = layout;
            _hasLayoutSignature = true;
            _revisions = revisions;
            _effectiveStateRevision = effectiveStateRevision;
            _pawnLabelPresentationMode = pawnLabelPresentationMode;
            _labelWorker = labelWorker;
            _labelWorkerLayoutRevision = layout.LayoutRevision;
            _hasEffectiveStateRevision = true;
            _snapshotRevision++;
            _topologyRevision++;
            _bestPawnIds.Clear();
            foreach (KeyValuePair<ushort, int> entry in bestPawnIds)
            {
                _bestPawnIds[entry.Key] = entry.Value;
            }
            CaptureSnapshotPawnIds(table);
            CapturePawnPresentationVersions(table);
            _preparedCapacityBytes = (_rows.Capacity * 40) + (_columns.Capacity * 40) +
                (_cells.Capacity * 56) + (_preparedRows.Capacity * 12) +
                (_pawnLabels.Capacity * 64) + (_cellIndexes.Capacity * sizeof(int));
            int maxPriority = WorkPrioritySystem.GetMaxPriority();
            WorkGridSnapshot snapshot = new WorkGridSnapshot(
                _topologyRevision,
                layout.LayoutRevision,
                _rows.ToSnapshot(),
                _columns.ToSnapshot(),
                _cells.ToSnapshot(),
                _cellIndexes.ToSnapshot(),
                _preparedRows.ToSnapshot(),
                _pawnLabels.ToSnapshot(),
                CaptureRetainedVisualKey(revisions, maxPriority));
            _slot.Publish(snapshot);
        }

        private static WorkGridRetainedVisualKey CaptureRetainedVisualKey(
            WorkGridRevisionSet revisions,
            int maxPriority)
        {
            return new WorkGridRetainedVisualKey(
                Mathf.RoundToInt(Prefs.UIScale * 1000f),
                revisions.SettingsThemeLanguageScale,
                maxPriority);
        }

        private void BuildRows(IReadOnlyList<WorkTabLayoutRow> layoutRows)
        {
            for (int i = 0; i < layoutRows.Count; i++)
            {
                WorkTabLayoutRow row = layoutRows[i];
                if (row.IsDivider)
                {
                    var divider = row.Divider;
                    Color color = divider?.DividerColor ?? Color.clear;
                    BetterWorkTabSettings settings = BetterWorkTabMod.Settings;
                    if (!BWTWorkTabEffectiveSettings.GetBool(SettingIDs.DividersCustomColors))
                    {
                        color = Color.gray;
                    }
                    color.a = Mathf.Max(color.a, settings?.dividerMinAlpha ?? 0.35f);
                    if (divider?.IsCollapsed ?? false)
                    {
                        color.a = Mathf.Clamp01(color.a * 0.6f);
                    }
                    _rows.Add(new WorkGridRowEntry(
                        WorkGridRowKind.Divider,
                        -1,
                        divider?.DividerName,
                        PackColor(color),
                        divider?.DisplayOrder ?? 0,
                        divider?.IsCollapsed ?? false,
                        PackColor(color),
                        WorkGridRowVisualFlags.HasBackground));
                }
                else
                {
                    Color background = Color.clear;
                    WorkGridRowVisualFlags rowFlags = WorkGridRowVisualFlags.None;
                    if (row.Pawn != null &&
                        PawnOrganizer.API.PawnColorDatabase.TryGetColor(row.Pawn, out Color pawnColor) &&
                        pawnColor.a > 0f)
                    {
                        background = new Color(
                            pawnColor.r,
                            pawnColor.g,
                            pawnColor.b,
                            Mathf.Clamp(pawnColor.a, 0.08f, 0.6f));
                        rowFlags = WorkGridRowVisualFlags.HasBackground;
                    }
                    _rows.Add(new WorkGridRowEntry(
                        WorkGridRowKind.Pawn,
                        row.Pawn?.thingIDNumber ?? -1,
                        null,
                        0,
                        0,
                        false,
                        PackColor(background),
                        rowFlags));
                }
            }
        }

        private void BuildColumns(
            IReadOnlyList<WorkTabLayoutColumn> layoutColumns,
            bool canSnapshotVanillaPriorityCells,
            out Dictionary<ushort, PawnColumnWorker_WorkPriority> priorityWorkers,
            out Dictionary<ushort, WorkTypeDef> priorityWorkTypes,
            out List<(ushort Index, WorkTypeDef WorkType, WorkTypeDef ParentVisualWorkType, WorkGiver WorkGiver)> cellColumns)
        {
            priorityWorkers = new Dictionary<ushort, PawnColumnWorker_WorkPriority>();
            priorityWorkTypes = new Dictionary<ushort, WorkTypeDef>();
            cellColumns = new List<(ushort, WorkTypeDef, WorkTypeDef, WorkGiver)>(layoutColumns.Count);
            for (int i = 0; i < layoutColumns.Count; i++)
            {
                WorkTabLayoutColumn column = layoutColumns[i];
                PawnColumnDef def = column.Column;
                WorkTypeDef sourceWorkType = def?.workType;
                WorkTypeDef workType = column.SubWorkParent ?? sourceWorkType;
                WorkGiver workGiver = null;
                if (TryResolveSubWorkColumn(
                        column,
                        out WorkGiver resolvedWorkGiver,
                        out WorkTypeDef resolvedParentWorkType))
                {
                    workGiver = resolvedWorkGiver;
                    workType = resolvedParentWorkType ?? workType;
                }
                object worker = def?.Worker;
                bool externalFluffyWorkGiver = FluffyWorkTabGateway.IsFluffyWorkGiverColumn(def);
                bool canPrepareParent = canSnapshotVanillaPriorityCells &&
                    !externalFluffyWorkGiver &&
                    WorkGridVanillaCompatibilityPolicy.CanSnapshotPriorityColumn(def);
                bool canPrepareCopyPaste =
                    WorkGridVanillaCompatibilityPolicy.CanPrepareCopyPasteWorkPriorities(def);
                WorkGridColumnWorkerKind workerKind = workGiver != null
                    ? WorkGridColumnWorkerKind.SubWorkPriority
                    : canPrepareCopyPaste
                        ? WorkGridColumnWorkerKind.CopyPasteWorkPriorities
                        : canPrepareParent
                            ? WorkGridColumnWorkerKind.WorkPriority
                            : worker is PawnColumnWorker_Label
                                ? WorkGridColumnWorkerKind.PawnLabel
                                : WorkGridColumnWorkerKind.Other;
                _columns.Add(new WorkGridColumnEntry(
                    (ushort)i,
                    workType?.shortHash ?? 0,
                    workGiver?.def?.shortHash ?? 0,
                    workType?.defName,
                    workGiver?.def?.defName,
                    worker?.GetType().FullName,
                    workerKind,
                    column.IsExpandBesideChild));
                WorkTypeDef cellWorkType = resolvedParentWorkType ?? sourceWorkType;
                if (cellWorkType != null && !externalFluffyWorkGiver &&
                    (workGiver != null || canPrepareParent))
                {
                    cellColumns.Add(((ushort)i, cellWorkType,
                        column.IsExpandBesideChild ? null : sourceWorkType, workGiver));
                }

                if (!column.IsExpandBesideChild &&
                    sourceWorkType != null &&
                    canPrepareParent &&
                    worker is PawnColumnWorker_WorkPriority priorityWorker &&
                    !priorityWorkers.ContainsKey(sourceWorkType.shortHash))
                {
                    priorityWorkers[sourceWorkType.shortHash] = priorityWorker;
                    priorityWorkTypes[sourceWorkType.shortHash] = sourceWorkType;
                }
            }
        }

        private void BuildCells(
            IReadOnlyList<WorkTabLayoutRow> layoutRows,
            List<(ushort Index, WorkTypeDef WorkType, WorkTypeDef ParentVisualWorkType, WorkGiver WorkGiver)> cellColumns,
            bool sameSnapshotColumns,
            WorkGridSnapshot previous,
            Dictionary<ushort, int> bestPawnIds,
            WorkGridIndexRange preparedRowRange)
        {
            var reusableCells = new Dictionary<long, WorkCellVisualState>();
            if (sameSnapshotColumns)
            {
                for (int i = 0; i < previous.Cells.Count; i++)
                {
                    WorkCellVisualState cell = previous.Cells[i];
                    reusableCells[ComposeCellKey(cell.PawnId, cell.ColumnIndex)] = cell;
                }
            }

            for (int rowIndex = preparedRowRange.Start; rowIndex < preparedRowRange.EndExclusive; rowIndex++)
            {
                Pawn pawn = layoutRows[rowIndex].Pawn;
                if (pawn == null)
                {
                    continue;
                }

                foreach (var column in cellColumns)
                {
                    WorkTypeDef parentVisualWorkType = column.ParentVisualWorkType;
                    int bestPawnId = parentVisualWorkType != null &&
                        bestPawnIds.TryGetValue(parentVisualWorkType.shortHash, out int resolvedBestPawnId)
                        ? resolvedBestPawnId
                        : -1;
                    if (column.WorkGiver == null &&
                        reusableCells.TryGetValue(
                            ComposeCellKey(pawn.thingIDNumber, column.Index),
                            out WorkCellVisualState reusable) &&
                        TryReuseParentCell(
                            reusable,
                            pawn,
                            column.WorkType,
                            column.Index,
                            bestPawnId,
                            out WorkCellVisualState reused))
                    {
                        _cells.Add(reused);
                    }
                    else
                    {
                        _cells.Add(BuildCell(
                            pawn,
                            column.WorkType,
                            parentVisualWorkType,
                            column.WorkGiver,
                            column.Index,
                            bestPawnId));
                    }
                }
            }
        }

        private void BuildPreparedRowSpans(uint revision)
        {
            int cellIndex = 0;
            for (int rowIndex = 0; rowIndex < _rows.Count; rowIndex++)
            {
                int firstCellIndex = cellIndex;
                int pawnId = _rows[rowIndex].PawnId;
                while (cellIndex < _cells.Count && _cells[cellIndex].PawnId == pawnId)
                {
                    cellIndex++;
                }

                _preparedRows.Add(new WorkGridPreparedRowSpan(
                    firstCellIndex,
                    cellIndex - firstCellIndex,
                    pawnId >= 0 ? revision : 0U));
            }
        }

        /// <summary>
        /// Publishes the dense row/column lookup with the topology that produced
        /// it. The renderer can then dispatch a prepared cell in O(1) without
        /// rebuilding an equivalent side cache from snapshot contents.
        /// </summary>
        private void BuildCellIndexes()
        {
            int length = checked(_rows.Count * _columns.Count);
            for (int index = 0; index < length; index++)
            {
                _cellIndexes.Add(-1);
            }

            int rowIndex = 0;
            for (int cellIndex = 0; cellIndex < _cells.Count; cellIndex++)
            {
                WorkCellVisualState cell = _cells[cellIndex];
                while (rowIndex < _rows.Count && _rows[rowIndex].PawnId != cell.PawnId)
                {
                    rowIndex++;
                }
                if (rowIndex >= _rows.Count)
                {
                    break;
                }

                _cellIndexes[(rowIndex * _columns.Count) + cell.ColumnIndex] = cellIndex;
            }
        }

        private static PawnColumnWorker_Label FindExactLabelWorker(
            IReadOnlyList<WorkTabLayoutColumn> columns)
        {
            for (int index = 0; index < columns.Count; index++)
            {
                PawnColumnDef column = columns[index].Column;
                if (column?.Worker?.GetType() == typeof(PawnColumnWorker_Label))
                {
                    return column.Worker as PawnColumnWorker_Label;
                }
            }
            return null;
        }

        private static bool CanPrepareLabelWorker(PawnColumnWorker_Label worker)
        {
            return worker != null &&
                   PriorityAuthorityBroker.ShouldRunBetterWorkTabPriorityFeatures &&
                   !SleekWorkTabGateway.SleekOwnsWorkTab &&
                   WorkGridVanillaCompatibilityPolicy.CanPrepareVanillaLabelCells(worker.def);
        }

        private bool CanReuseRosterCellVisuals(
            WorkGridSnapshot previous,
            PawnTable table,
            WorkGridRevisionSet revisions)
        {
            return previous != null &&
                   (_revisions.CapabilitySkill == revisions.CapabilitySkill ||
                    AreCachedPawnPresentationVersionsCurrent(table)) &&
                   _revisions.ScheduleHour == revisions.ScheduleHour &&
                   _revisions.SubWorkOverride == revisions.SubWorkOverride &&
                   _revisions.SettingsThemeLanguageScale == revisions.SettingsThemeLanguageScale;
        }

        private bool PriorityChangesOnlyAffectNewPawns(
            IReadOnlyList<WorkGridPriorityKey> priorityDirtyKeys)
        {
            if (priorityDirtyKeys == null || priorityDirtyKeys.Count == 0)
            {
                return false;
            }

            for (int i = 0; i < priorityDirtyKeys.Count; i++)
            {
                if (_snapshotPawnIds.Contains(priorityDirtyKeys[i].PawnId))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool HaveSameSnapshotColumns(
            WorkGridSnapshot previous,
            ContiguousBuffer<WorkGridColumnEntry> columns)
        {
            if (previous == null || previous.Columns.Count != columns.Count)
            {
                return false;
            }

            for (int i = 0; i < columns.Count; i++)
            {
                WorkGridColumnEntry left = previous.Columns[i];
                WorkGridColumnEntry right = columns[i];
                if (left.WorkTypeId != right.WorkTypeId ||
                    left.WorkGiverId != right.WorkGiverId ||
                    left.WorkerKind != right.WorkerKind ||
                    left.IsExpandBesideChild != right.IsExpandBesideChild)
                {
                    return false;
                }
            }

            return true;
        }

        private static bool TryReuseParentCell(
            WorkCellVisualState previous,
            Pawn pawn,
            WorkTypeDef workType,
            ushort columnIndex,
            int bestPawnId,
            out WorkCellVisualState reused)
        {
            reused = default;
            if (previous.PawnId != pawn.thingIDNumber ||
                previous.WorkTypeId != workType.shortHash ||
                previous.ColumnIndex != columnIndex)
            {
                return false;
            }

            int priority = ParentPriorityRead.GetObserved(pawn, workType);
            if (previous.Priority != priority)
            {
                return false;
            }

            WorkCellVisualFlags flags = previous.Flags &
                ~(WorkCellVisualFlags.BestPawn | WorkCellVisualFlags.ManualPriorityMode);
            if (pawn.thingIDNumber == bestPawnId)
            {
                flags |= WorkCellVisualFlags.BestPawn;
            }
            if (ParentPriorityRead.GetObservedManualMode(
                    pawn,
                    workType,
                    true))
            {
                flags |= WorkCellVisualFlags.ManualPriorityMode;
            }

            reused = new WorkCellVisualState(
                pawn.thingIDNumber,
                workType.shortHash,
                columnIndex,
                previous.Priority,
                previous.SkillBand,
                previous.SkillBlend,
                previous.Passion,
                previous.PriorityColor,
                flags);
            return true;
        }

        private static long ComposeCellKey(int pawnId, ushort columnIndex)
        {
            return ((long)pawnId << 16) | columnIndex;
        }

        private static int ComputeLayoutSignature(IWorkTabLayoutController layout)
        {
            unchecked
            {
                int hash = 17;
                IReadOnlyList<WorkTabLayoutRow> rows = layout.Rows;
                hash = (hash * 31) + rows.Count;
                for (int i = 0; i < rows.Count; i++)
                {
                    WorkTabLayoutRow row = rows[i];
                    hash = (hash * 31) + (row.Pawn?.thingIDNumber ?? 0);
                    hash = (hash * 31) + (row.Divider?.DisplayOrder ?? 0);
                    hash = (hash * 31) + ((row.Divider?.IsCollapsed ?? false) ? 1 : 0);
                    hash = (hash * 31) + StringComparer.Ordinal.GetHashCode(row.Divider?.DividerName ?? string.Empty);
                    hash = (hash * 31) + unchecked((int)PackColor(row.Divider?.DividerColor ?? Color.clear));
                }

                IReadOnlyList<WorkTabLayoutColumn> columns = layout.Columns;
                hash = (hash * 31) + columns.Count;
                for (int i = 0; i < columns.Count; i++)
                {
                    WorkTabLayoutColumn column = columns[i];
                    TryResolveSubWorkColumn(
                        column,
                        out WorkGiver workGiver,
                        out WorkTypeDef parentWorkType);
                    hash = (hash * 31) + (column.Column?.shortHash ?? 0);
                    hash = (hash * 31) + ((parentWorkType ?? column.SubWorkParent)?.shortHash ?? 0);
                    hash = (hash * 31) + (workGiver?.def?.shortHash ?? 0);
                    hash = (hash * 31) + (column.IsExpandBesideChild ? 1 : 0);
                }

                return hash;
            }
        }

        private static bool TryResolveSubWorkColumn(
            WorkTabLayoutColumn column,
            out WorkGiver workGiver,
            out WorkTypeDef parentWorkType)
        {
            workGiver = null;
            parentWorkType = null;
            if (!SubWorkDrilldownState.TryGetWorkGiverForColumn(
                column,
                out WorkGiver resolvedWorkGiver,
                out WorkTypeDef resolvedParentWorkType,
                out _)
                || resolvedWorkGiver?.def == null)
            {
                return false;
            }

            workGiver = resolvedWorkGiver;
            parentWorkType = resolvedParentWorkType;
            return true;
        }

        private static WorkCellVisualState BuildCell(
            Pawn pawn,
            WorkTypeDef workType,
            WorkTypeDef parentVisualWorkType,
            WorkGiver workGiver,
            ushort columnIndex,
            int bestPawnId)
        {
            WorkGiverCellPresentationCache.CellPresentation subWorkPresentation = null;
            WorkGridSubWorkVisualState subWorkVisual = default;
            if (workGiver != null)
            {
                subWorkPresentation = WorkGiverCellPresentationCache.Resolve(
                    workGiver,
                    workType,
                    pawn);
                subWorkVisual = new WorkGridSubWorkVisualState(
                    subWorkPresentation.WorkBoxVisual,
                    (byte)WorkPrioritySystem.ClampPriority(
                        subWorkPresentation.EffectivePriority),
                    subWorkPresentation.HasPawnOverride,
                    subWorkPresentation.HasScheduleIndicator,
                    !subWorkPresentation.WorkTypeDisabled &&
                    subWorkPresentation.ParentPriority > WorkPrioritySystem.DisabledPriority);
            }

            WorkBoxVisualState visual;
            if (parentVisualWorkType == null && workGiver != null)
            {
                // Expand-beside draws only the prepared child. Do not compute a
                // parent visual that this snapshot cell will never consume.
                visual = subWorkPresentation.WorkBoxVisual;
            }
            else
            {
                // Focus view reuses the original work-type column and crossfades
                // its parent box behind the prepared child box.
                WorkTypeDef visualWorkType = parentVisualWorkType ?? workType;
                int priority = ParentPriorityRead.GetObserved(pawn, visualWorkType);
                bool disabled = pawn.WorkTypeIsDisabled(visualWorkType);
                bool ageDisabled = pawn.IsWorkTypeDisabledByAge(visualWorkType, out _);
                bool incapable = !WorkTabActionability.CanApplyAnyWorkGiver(pawn, visualWorkType);
                bool overrideRing = WorkGiverReassignmentManager.LockedSubWorkOverridesDisabledParent() &&
                                    !disabled &&
                                    priority <= WorkPrioritySystem.DisabledPriority &&
                                    WorkGiverReassignmentManager.HasEnabledPawnOverrideForWorkType(
                                        pawn,
                                        visualWorkType);
                visual = PreparedWorkBoxRenderer.Capture(
                    pawn,
                    visualWorkType,
                    priority,
                    disabled,
                    incapable,
                    ageDisabled,
                    overrideRing,
                    priority > WorkPrioritySystem.DisabledPriority,
                    bestPawnId);
            }

            return new WorkCellVisualState(
                pawn.thingIDNumber,
                workType.shortHash,
                columnIndex,
                visual.Priority,
                visual.SkillBand,
                visual.SkillBlend,
                visual.Passion,
                visual.PriorityColor,
                visual.Flags,
                subWorkVisual);
        }

        private static int FindBestPawnId(
            PawnTable table,
            WorkTypeDef workType,
            PawnColumnWorker_WorkPriority worker)
        {
            if (workType == null || worker == null || table?.cachedPawns == null)
            {
                return -1;
            }

            Pawn bestPawn = null;
            for (int i = 0; i < table.cachedPawns.Count; i++)
            {
                Pawn candidate = table.cachedPawns[i];
                if (!IsEligibleBestPawn(candidate, workType))
                {
                    continue;
                }

                if (bestPawn == null || worker.Compare(candidate, bestPawn) > 0)
                {
                    bestPawn = candidate;
                }
            }
            return bestPawn?.thingIDNumber ?? -1;
        }

        private List<Pawn> FindPureRosterAdditions(PawnTable table)
        {
            if (table?.cachedPawns == null || _snapshotPawnIds.Count == 0)
            {
                return null;
            }

            var currentIds = new HashSet<int>();
            var additions = new List<Pawn>();
            for (int i = 0; i < table.cachedPawns.Count; i++)
            {
                Pawn pawn = table.cachedPawns[i];
                if (pawn == null || !currentIds.Add(pawn.thingIDNumber))
                {
                    continue;
                }

                if (!_snapshotPawnIds.Contains(pawn.thingIDNumber))
                {
                    additions.Add(pawn);
                }
            }

            if (currentIds.Count < _snapshotPawnIds.Count)
            {
                return null;
            }
            foreach (int pawnId in _snapshotPawnIds)
            {
                if (!currentIds.Contains(pawnId))
                {
                    return null;
                }
            }

            return additions;
        }

        private static bool TryFindBestPawnIdAfterAdditions(
            PawnTable table,
            WorkTypeDef workType,
            PawnColumnWorker_WorkPriority worker,
            int previousBestPawnId,
            List<Pawn> additions,
            out int bestPawnId)
        {
            bestPawnId = -1;
            if (table?.cachedPawns == null || workType == null || worker == null || additions == null)
            {
                return false;
            }

            Pawn bestPawn = null;
            if (previousBestPawnId >= 0)
            {
                for (int i = 0; i < table.cachedPawns.Count; i++)
                {
                    Pawn pawn = table.cachedPawns[i];
                    if (pawn?.thingIDNumber == previousBestPawnId)
                    {
                        bestPawn = pawn;
                        break;
                    }
                }

                if (!IsEligibleBestPawn(bestPawn, workType))
                {
                    return false;
                }
            }

            for (int i = 0; i < additions.Count; i++)
            {
                Pawn candidate = additions[i];
                if (!IsEligibleBestPawn(candidate, workType))
                {
                    continue;
                }

                if (bestPawn == null || worker.Compare(candidate, bestPawn) > 0)
                {
                    bestPawn = candidate;
                }
            }

            bestPawnId = bestPawn?.thingIDNumber ?? -1;
            return true;
        }

        private void CaptureSnapshotPawnIds(PawnTable table)
        {
            _snapshotPawnIds.Clear();
            for (int i = 0; table?.cachedPawns != null && i < table.cachedPawns.Count; i++)
            {
                Pawn pawn = table.cachedPawns[i];
                if (pawn != null)
                {
                    _snapshotPawnIds.Add(pawn.thingIDNumber);
                }
            }
        }

        private void CapturePawnPresentationVersions(PawnTable table)
        {
            _pawnDynamicVersions.Clear();
            _skillRevision = WorkGiverPresentationInvalidation.SkillRevision;
            for (int i = 0; table?.cachedPawns != null && i < table.cachedPawns.Count; i++)
            {
                Pawn pawn = table.cachedPawns[i];
                if (pawn != null)
                {
                    _pawnDynamicVersions[pawn.thingIDNumber] =
                        WorkGiverPresentationInvalidation.GetPawnDynamicVersion(pawn);
                }
            }
        }

        private bool AreCachedPawnPresentationVersionsCurrent(PawnTable table)
        {
            if (table?.cachedPawns == null ||
                _skillRevision != WorkGiverPresentationInvalidation.SkillRevision)
            {
                return false;
            }

            int matched = 0;
            for (int i = 0; i < table.cachedPawns.Count; i++)
            {
                Pawn pawn = table.cachedPawns[i];
                if (pawn == null ||
                    !_pawnDynamicVersions.TryGetValue(pawn.thingIDNumber, out int previousVersion))
                {
                    continue;
                }

                if (previousVersion != WorkGiverPresentationInvalidation.GetPawnDynamicVersion(pawn))
                {
                    return false;
                }
                matched++;
            }

            return matched == _pawnDynamicVersions.Count;
        }

        private static bool IsEligibleBestPawn(Pawn pawn, WorkTypeDef workType)
        {
            return pawn != null &&
                   !pawn.Dead &&
                   pawn.workSettings != null &&
                   pawn.workSettings.EverWork &&
                   !pawn.WorkTypeIsDisabled(workType) &&
                   WorkTabActionability.CanApplyAnyWorkGiver(pawn, workType);
        }

        private static uint PackColor(Color color)
        {
            Color32 packed = color;
            return (uint)(packed.r | (packed.g << 8) | (packed.b << 16) | (packed.a << 24));
        }

        private static bool EqualConsumedRevisions(WorkGridRevisionSet left, WorkGridRevisionSet right)
        {
            return left.GameState == right.GameState &&
                   left.PawnLabel == right.PawnLabel &&
                   left.Priority == right.Priority &&
                   left.CapabilitySkill == right.CapabilitySkill &&
                   left.ScheduleHour == right.ScheduleHour &&
                   left.SubWorkOverride == right.SubWorkOverride &&
                   left.SettingsThemeLanguageScale == right.SettingsThemeLanguageScale;
        }

        private static bool EqualNonPriorityConsumedRevisions(WorkGridRevisionSet left, WorkGridRevisionSet right)
        {
            return left.GameState == right.GameState &&
                   left.PawnLabel == right.PawnLabel &&
                   left.CapabilitySkill == right.CapabilitySkill &&
                   left.ScheduleHour == right.ScheduleHour &&
                   left.SubWorkOverride == right.SubWorkOverride &&
                   left.SettingsThemeLanguageScale == right.SettingsThemeLanguageScale;
        }
    }
}
