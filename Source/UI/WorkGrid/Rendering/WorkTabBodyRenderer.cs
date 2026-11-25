using System;
using System.Collections.Generic;
using Better_Work_Tab;
using Better_Work_Tab.Features;
using Better_Work_Tab.Features.Dividers;
using Better_Work_Tab.Features.RaisedPriorityMaximum;
using Better_Work_Tab.Features.TimePriority;
using Better_Work_Tab.Features.Tutorial;
using Better_Work_Tab.Features.WorkGiverReassignments;
using Better_Work_Tab.Mod_Support.Multiplayer;
using Better_Work_Tab.Mod_Support.Multiplayer.Features.Layouts;
using Better_Work_Tab.ModSupport.Mods.FluffyWorkTab;
using Better_Work_Tab.ModSupport.Mods.SleekWorkPriorities;
using Better_Work_Tab.PawnOrganizer;
using Better_Work_Tab.PawnOrganizer.API;
using Better_Work_Tab.PawnOrganizer.Data;
using Better_Work_Tab.UI.RuleBuilder;
using Better_Work_Tab.UI;
using Better_Work_Tab.UI.Headers;
using Better_Work_Tab.UI.Settings;
using Better_Work_Tab.UI.WorkGiverReassignments;
using Better_Work_Tab.UI.WorkGrid.Compatibility;
using Better_Work_Tab.UI.WorkGrid.Contracts;
using Better_Work_Tab.UI.WorkGrid.Layout;
using Better_Work_Tab.UI.WorkGrid.Projection;
using Better_Work_Tab.UI.WorkGrid.Snapshots;
using RimWorld;
using Spine.Profiling;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace Better_Work_Tab.UI.WorkGrid.Rendering
{
    /// <summary>
    /// Owns the scroll-view body of the Work tab, including row presentation and
    /// body geometry used by the surrounding interaction routes.
    /// </summary>
    internal sealed class WorkTabBodyRenderer
    {
        private const float MinimumPawnRenderHeight = 30f;
        private const float HorizontalCullBuffer = 64f;
        private const float RowCullBuffer = 60f;

        private readonly WorkTabViewportController _viewportController;
        private readonly List<WorkTabLayoutColumn> _visibleRenderColumns = new List<WorkTabLayoutColumn>(64);
        private readonly List<InspectionColumnBinding> _inspectionColumnBindings =
            new List<InspectionColumnBinding>(64);
        private readonly WorkGridInspectionColumnIndex _inspectionColumnIndex =
            new WorkGridInspectionColumnIndex();
        private readonly Dictionary<int, int> _inspectionVisibleRows =
            new Dictionary<int, int>();
        private readonly List<int> _inspectionVisiblePawnRows = new List<int>(32);
        private readonly Dictionary<int, float> _inspectionVisibleRowOffsets =
            new Dictionary<int, float>();
        private readonly Dictionary<int, WorkGridInspectionCellKind> _inspectionGlobalColumns =
            new Dictionary<int, WorkGridInspectionCellKind>();
        private readonly WorkGridInspectionCellMasks _inspectionCellMasks =
            new WorkGridInspectionCellMasks();
        private IReadOnlyList<WorkTabLayoutColumn> _inspectionBindingColumns;
        private int _inspectionBindingLayoutRevision = int.MinValue;
        private int _inspectionBindingSubWorkRevision = int.MinValue;
        private readonly struct InspectionColumnBinding
        {
            internal InspectionColumnBinding(
                WorkTypeDef workType,
                WorkGiverDef workGiver,
                bool isExpandBesideChild,
                bool isPriorityCell)
            {
                WorkType = workType;
                WorkGiver = workGiver;
                IsExpandBesideChild = isExpandBesideChild;
                IsPriorityCell = isPriorityCell;
            }

            internal WorkTypeDef WorkType { get; }
            internal WorkGiverDef WorkGiver { get; }
            internal bool IsExpandBesideChild { get; }
            internal bool IsPriorityCell { get; }
        }

        internal WorkTabBodyRenderer(WorkTabViewportController viewportController)
        {
            _viewportController = viewportController ??
                throw new ArgumentNullException(nameof(viewportController));
        }

        internal void DrawRows(
            in WorkTabView view,
            WorkTabViewport viewport,
            IWorkGridSnapshotLayer snapshotLayer)
        {
            PawnTable table = view.Table;
            IWorkTabLayoutController layout = view.Layout;
            IWorkGridPreviewPort preview = view.Preview;
            if (layout == null)
            {
                return;
            }

            var rowDescriptors = layout.GetRowDescriptors();
            var columns = layout.Columns;
            if (rowDescriptors == null || rowDescriptors.Count == 0 ||
                columns == null || columns.Count == 0)
            {
                table.scrollPosition = Vector2.zero;
                return;
            }

            WorkTabHorizontalScrollbarDragResult horizontalScrollbarDrag =
                _viewportController.PrepareHorizontalScrollbarDrag(
                    viewport.OutRect, viewport.ViewRect, table.scrollPosition, Event.current);

            // Unity exposes a physical Shift plus vertical wheel as delta.x.
            // Route that one encoding before BeginScrollView can treat it as a
            // horizontal scroll; ordinary wheel and scrollbar input stay native.
            if (_viewportController.TryApplyShiftTranslatedVerticalWheel(
                    ref table.scrollPosition,
                    Event.current))
            {
                Event.current.Use();
            }

            Widgets.BeginScrollView(viewport.OutRect, ref table.scrollPosition, viewport.ViewRect);
            try
            {
                ApplyAndCaptureHorizontalViewportDrag(
                    table,
                    in horizontalScrollbarDrag);

                if (Event.current.type == EventType.Layout)
                {
                    return;
                }

                if (snapshotLayer is IWorkGridRowEventTraversalPolicy traversalPolicy &&
                    !traversalPolicy.ShouldTraverseRows(Event.current))
                {
                    return;
                }

                WorkTabLayoutColumn? nameColumn = FindNameColumn(columns);
                IReadOnlyList<WorkTabLayoutColumn> renderColumns =
                    PrepareVisibleRenderColumns(columns, viewport, table.scrollPosition.x, snapshotLayer);
                WorkGridGeometrySnapshot rowGeometry = layout.GeometrySnapshot;
                if (rowGeometry != null && rowGeometry.Rows.Count != rowDescriptors.Count)
                {
                    rowGeometry = null;
                }
                WorkGridIndexRange visibleRows = PrepareVisibleRowRange(
                    rowDescriptors.Count,
                    rowGeometry,
                    viewport,
                    table.scrollPosition.y);
                WorkGridIndexRange visibleColumns = PrepareVisibleColumnRange(
                    columns.Count,
                    renderColumns.Count,
                    snapshotLayer);

                var pass = new WorkTabBodyDrawPass(
                    table: table,
                    rows: rowDescriptors,
                    columns: columns,
                    renderColumns: renderColumns,
                    nameColumn: nameColumn,
                    snapshotLayer: snapshotLayer,
                    rowGeometry: rowGeometry,
                    visibleRows: visibleRows,
                    visibleColumns: visibleColumns,
                    preview: preview,
                    layout: layout,
                    viewport: viewport,
                    totalWidth: CalculateTotalColumnWidth(columns),
                    totalHeight: layout.ContentHeight);
                DrawOrderedPhases(in pass);
            }
            finally
            {
                Widgets.EndScrollView();
            }
        }

        private void ApplyAndCaptureHorizontalViewportDrag(
            PawnTable table,
            in WorkTabHorizontalScrollbarDragResult horizontalScrollbarDrag)
        {
            if (horizontalScrollbarDrag.ApplyCapturedScroll)
            {
                Vector2 scrollPosition = table.scrollPosition;
                scrollPosition.x = horizontalScrollbarDrag.CapturedScrollX;
                table.scrollPosition = scrollPosition;
            }

            _viewportController.CaptureHorizontalScrollbarDragIfNeeded(
                in horizontalScrollbarDrag,
                table.scrollPosition);
        }

        private IReadOnlyList<WorkTabLayoutColumn> PrepareVisibleRenderColumns(
            IReadOnlyList<WorkTabLayoutColumn> columns,
            WorkTabViewport viewport,
            float horizontalScrollX,
            IWorkGridSnapshotLayer snapshotLayer)
        {
            if (snapshotLayer != null ||
                viewport.ViewRect.width <= viewport.OutRect.width + 0.5f)
            {
                return columns;
            }

            float visibleLeft = horizontalScrollX - HorizontalCullBuffer;
            float visibleRight = horizontalScrollX + viewport.OutRect.width + HorizontalCullBuffer;
            _visibleRenderColumns.Clear();
            for (int i = 0; i < columns.Count; i++)
            {
                WorkTabLayoutColumn column = columns[i];
                WorkGridAnimatedColumnGeometry geometry =
                    WorkGridInteractionGeometry.GetAnimatedColumn(column);
                if (geometry.BodyContentX + geometry.Width >= visibleLeft &&
                    geometry.BodyContentX <= visibleRight)
                {
                    _visibleRenderColumns.Add(column);
                }
            }

            return _visibleRenderColumns;
        }

        private static WorkGridIndexRange PrepareVisibleRowRange(
            int rowCount,
            WorkGridGeometrySnapshot rowGeometry,
            WorkTabViewport viewport,
            float verticalScrollY)
        {
            WorkGridIndexRange visibleRows = rowGeometry == null
                ? new WorkGridIndexRange(0, rowCount)
                : rowGeometry.GetVisibleRowRange(
                    viewport.OutRect,
                    verticalScrollY,
                    RowCullBuffer);
            return ClampRange(visibleRows, rowCount);
        }

        private static WorkGridIndexRange PrepareVisibleColumnRange(
            int columnCount,
            int renderColumnCount,
            IWorkGridSnapshotLayer snapshotLayer)
        {
            return snapshotLayer is IWorkGridVisibleColumnRangeProvider rangeProvider
                ? ClampRange(rangeProvider.VisibleColumnRange, columnCount)
                : new WorkGridIndexRange(0, renderColumnCount);
        }

        private void DrawOrderedPhases(in WorkTabBodyDrawPass pass)
        {
            if (SpineTiming.Enabled)
            {
                DrawTimedPhases(pass);
                return;
            }

            DrawAllHighlights(
                pass.Rows, pass.Columns, pass.TotalWidth, pass.TotalHeight,
                pass.RowGeometry, pass.VisibleRows);
            DrawAllRowContent(
                pass.Table, pass.Rows, pass.RenderColumns, pass.ViewWidth,
                pass.NameColumn, pass.SnapshotLayer, pass.RowGeometry,
                pass.VisibleRows, pass.VisibleColumns);
            DrawRowSeparators(
                pass.Rows, pass.ViewWidth, pass.RowGeometry, pass.VisibleRows);
            DrawPreviewMembershipIndicators(
                pass.Rows, pass.TotalWidth, pass.RowGeometry, pass.VisibleRows, pass.Preview);
            DrawPreviewInspectionHighlights(
                pass.Rows, pass.Columns, pass.TotalWidth, pass.RowGeometry, pass.VisibleRows,
                pass.Layout.LayoutRevision, pass.Table.scrollPosition.x,
                pass.ViewportWidth, pass.Preview);
        }

        private void DrawTimedPhases(WorkTabBodyDrawPass pass)
        {
            SpineTiming.Time("WorkTab.Rows.DrawAllHighlights", () =>
                DrawAllHighlights(
                    pass.Rows, pass.Columns, pass.TotalWidth, pass.TotalHeight,
                    pass.RowGeometry, pass.VisibleRows));
            SpineTiming.Time("WorkTab.Rows.DrawAllRowContent", () => DrawAllRowContent(
                pass.Table, pass.Rows, pass.RenderColumns, pass.ViewWidth,
                pass.NameColumn, pass.SnapshotLayer, pass.RowGeometry,
                pass.VisibleRows, pass.VisibleColumns));
            SpineTiming.Time("WorkTab.Rows.DrawRowSeparators", () =>
                DrawRowSeparators(
                    pass.Rows, pass.ViewWidth,
                    pass.RowGeometry, pass.VisibleRows));
            SpineTiming.Time("WorkTab.Rows.DrawPreviewMembership", () =>
                DrawPreviewMembershipIndicators(
                    pass.Rows, pass.TotalWidth, pass.RowGeometry,
                    pass.VisibleRows, pass.Preview));
            SpineTiming.Time("WorkTab.Rows.DrawPreviewInspection", () =>
                DrawPreviewInspectionHighlights(
                    pass.Rows, pass.Columns, pass.TotalWidth, pass.RowGeometry,
                    pass.VisibleRows, pass.Layout.LayoutRevision,
                    pass.Table.scrollPosition.x, pass.ViewportWidth, pass.Preview));
        }

        /// <summary>
        /// Carries inputs for one body draw. Row geometry and visibility ranges
        /// are captured together after applying the horizontal scroll drag.
        /// </summary>
        private readonly struct WorkTabBodyDrawPass
        {
            internal WorkTabBodyDrawPass(
                PawnTable table,
                List<RowDescriptor> rows,
                IReadOnlyList<WorkTabLayoutColumn> columns,
                IReadOnlyList<WorkTabLayoutColumn> renderColumns,
                WorkTabLayoutColumn? nameColumn,
                IWorkGridSnapshotLayer snapshotLayer,
                WorkGridGeometrySnapshot rowGeometry,
                WorkGridIndexRange visibleRows,
                WorkGridIndexRange visibleColumns,
                IWorkGridPreviewPort preview,
                IWorkTabLayoutController layout,
                WorkTabViewport viewport,
                float totalWidth,
                float totalHeight)
            {
                Table = table;
                Rows = rows;
                Columns = columns;
                RenderColumns = renderColumns;
                NameColumn = nameColumn;
                SnapshotLayer = snapshotLayer;
                RowGeometry = rowGeometry;
                VisibleRows = visibleRows;
                VisibleColumns = visibleColumns;
                Preview = preview;
                Layout = layout;
                ViewWidth = viewport.ViewRect.width;
                ViewportWidth = viewport.OutRect.width;
                TotalWidth = totalWidth;
                TotalHeight = totalHeight;
            }

            internal PawnTable Table { get; }
            internal List<RowDescriptor> Rows { get; }
            internal IReadOnlyList<WorkTabLayoutColumn> Columns { get; }
            internal IReadOnlyList<WorkTabLayoutColumn> RenderColumns { get; }
            internal WorkTabLayoutColumn? NameColumn { get; }
            internal IWorkGridSnapshotLayer SnapshotLayer { get; }
            internal WorkGridGeometrySnapshot RowGeometry { get; }
            internal WorkGridIndexRange VisibleRows { get; }
            internal WorkGridIndexRange VisibleColumns { get; }
            internal IWorkGridPreviewPort Preview { get; }
            internal IWorkTabLayoutController Layout { get; }
            internal float ViewWidth { get; }
            internal float ViewportWidth { get; }
            internal float TotalWidth { get; }
            internal float TotalHeight { get; }
        }

        private void DrawPreviewMembershipIndicators(
            List<RowDescriptor> rowDescriptors,
            float totalWidth,
            WorkGridGeometrySnapshot rowGeometry,
            WorkGridIndexRange visibleRows,
            IWorkGridPreviewPort preview)
        {
            if (preview == null || !preview.IsActive)
            {
                return;
            }

            float currentY = 0f;
            for (int rowIndex = visibleRows.Start; rowIndex < visibleRows.EndExclusive; rowIndex++)
            {
                if (rowGeometry != null)
                {
                    currentY = rowGeometry.Rows[rowIndex].OffsetY;
                }

                RowDescriptor descriptor = rowDescriptors[rowIndex];
                if (descriptor?.Pawn != null &&
                    preview.TryGetMembershipPresentation(
                        descriptor.Pawn,
                        out WorkGridPreviewMembershipState state,
                        out string tooltip))
                {
                    DrawPreviewMembershipIndicator(
                        new Rect(0f, currentY, totalWidth, descriptor.Height),
                        state,
                        tooltip);
                }

                if (rowGeometry == null)
                {
                    currentY += descriptor?.Height ?? 0f;
                }
            }
        }

        private static void DrawPreviewMembershipIndicator(
            Rect rowRect,
            WorkGridPreviewMembershipState state,
            string tooltip)
        {
            Color accent;
            Color fill = Color.clear;
            switch (state)
            {
                case WorkGridPreviewMembershipState.Included:
                    accent = new Color(0.30f, 0.74f, 0.66f, 0.88f);
                    break;
                case WorkGridPreviewMembershipState.New:
                    accent = new Color(0.95f, 0.72f, 0.28f, 0.92f);
                    fill = new Color(0.95f, 0.72f, 0.28f, 0.055f);
                    break;
                case WorkGridPreviewMembershipState.OutsideScope:
                    accent = new Color(0.55f, 0.58f, 0.60f, 0.78f);
                    fill = new Color(0f, 0f, 0f, 0.09f);
                    break;
                case WorkGridPreviewMembershipState.ExplicitlyExcluded:
                    accent = new Color(0.82f, 0.36f, 0.36f, 0.92f);
                    fill = new Color(0.70f, 0.16f, 0.16f, 0.07f);
                    break;
                case WorkGridPreviewMembershipState.Missing:
                    accent = new Color(0.68f, 0.38f, 0.38f, 0.82f);
                    fill = new Color(0f, 0f, 0f, 0.08f);
                    break;
                default:
                    return;
            }

            if (fill.a > 0f)
            {
                Widgets.DrawBoxSolid(rowRect, fill);
            }

            Rect markerRect = new Rect(
                rowRect.xMin,
                rowRect.yMin,
                Mathf.Min(4f, rowRect.width),
                rowRect.height);
            if (markerRect.width > 0f && markerRect.height > 0f)
            {
                Widgets.DrawBoxSolid(markerRect, accent);
                if (!string.IsNullOrEmpty(tooltip))
                {
                    TooltipHandler.TipRegion(markerRect, tooltip);
                }
            }
        }

        internal bool TryGetRowAt(
            in WorkTabView view,
            Vector2 mousePosition,
            out WorkTabLayoutRow row)
        {
            row = default;
            IWorkTabLayoutController layout = view.Layout;
            return view.HasMatchingLayoutRevision &&
                   layout != null &&
                   layout.TryGetRowAt(mousePosition, out row);
        }

        internal bool TryGetBodyColumnAt(
            in WorkTabView view,
            Vector2 mousePosition,
            out WorkTabLayoutColumn column)
        {
            column = default;
            IWorkTabLayoutController layout = view.Layout;
            return view.HasMatchingLayoutRevision &&
                   layout != null &&
                   layout.TryGetBodyColumnAt(mousePosition, out column);
        }

        internal bool TryGetPriorityBoxHit(
            in WorkTabView view,
            WorkTabLayoutRow row,
            WorkTabLayoutColumn column,
            Vector2 mousePosition,
            out Rect priorityBoxRect)
        {
            priorityBoxRect = default;
            if (!view.HasMatchingLayoutRevision ||
                row.Pawn == null ||
                row.VisualIndex < 0 ||
                row.VisualIndex >= view.Geometry.Rows.Count ||
                (!(column.Column?.Worker is PawnColumnWorker_WorkPriority) &&
                 !WorkGridVanillaCompatibilityPolicy.CanSnapshotPriorityColumn(column.Column)))
            {
                return false;
            }

            Rect rowRect = view.Geometry.GetRowScreenRect(
                row.VisualIndex,
                view.Table.scrollPosition);
            Rect cellRect = WorkGridInteractionGeometry.GetAnimatedBodyScreenRect(column, rowRect);
            priorityBoxRect = WorkPriorityCellGeometry.GetPriorityBoxRect(cellRect);
            return priorityBoxRect.Contains(mousePosition);
        }

        private static float CalculateTotalColumnWidth(IReadOnlyList<WorkTabLayoutColumn> columns)
        {
            float totalWidth = 0f;
            for (int i = 0; i < columns.Count; i++)
            {
                totalWidth += columns[i].Width;
            }

            return totalWidth;
        }

        private static void DrawAllHighlights(
            List<RowDescriptor> rowDescriptors,
            IReadOnlyList<WorkTabLayoutColumn> columns,
            float totalWidth,
            float totalHeight,
            WorkGridGeometrySnapshot rowGeometry,
            WorkGridIndexRange visibleRows)
        {
            if (!BWTWorkTabEffectiveSettings.GetBool(SettingIDs.FeaturesHighlights))
            {
                return;
            }

            bool timePriorityOwnsMouse = TimePriorityScheduleEditor.OwnsCurrentMousePosition ||
                                         BWTWorkTabTutorial.OwnsCurrentPointer;
            ResolveHoveredHighlight(
                columns, totalHeight, timePriorityOwnsMouse,
                out WorkTabLayoutColumn? hoveredColumn,
                out WorkTypeDef hoveredWorkType);

            if (hoveredWorkType == null && !timePriorityOwnsMouse)
            {
                hoveredWorkType = PawnColumnWorker_WorkPriority_DoHeader_Patch.HoveredWorkType;
            }

            MouseStateManager.UpdateHoverState(hoveredColumn);

            var cachedSimilarWorktypes = hoveredWorkType != null
                ? WorkColumnOrderManager.GetSimilarWorktypes(hoveredWorkType)
                : null;

            Pawn highlightedPawn = HighlightState.GetHighlightedPawn();
            WorkTypeDef highlightedWorkType = HighlightState.GetHighlightedWorkType();
            WorkGiverDef highlightedWorkGiver = HighlightState.GetHighlightedWorkGiver();
            bool floatMenuOpen = Find.WindowStack?.IsOpen<FloatMenu>() == true;

            DrawPawnRowHighlights(
                rowDescriptors, totalWidth, rowGeometry, visibleRows,
                highlightedPawn, timePriorityOwnsMouse, floatMenuOpen);
            DrawDividerHighlights(
                rowDescriptors, totalWidth, rowGeometry, visibleRows,
                timePriorityOwnsMouse, floatMenuOpen);
            DrawColumnHighlights(
                columns, totalHeight, hoveredWorkType, cachedSimilarWorktypes,
                highlightedWorkType, highlightedWorkGiver,
                timePriorityOwnsMouse, floatMenuOpen);
        }

        private static void ResolveHoveredHighlight(
            IReadOnlyList<WorkTabLayoutColumn> columns, float totalHeight,
            bool timePriorityOwnsMouse,
            out WorkTabLayoutColumn? hoveredColumn,
            out WorkTypeDef hoveredWorkType)
        {
            hoveredColumn = null;
            hoveredWorkType = null;
            if (!BWTWorkTabEffectiveSettings.GetBool(SettingIDs.HighlightsHover) ||
                timePriorityOwnsMouse)
            {
                return;
            }

            for (int i = 0; i < columns.Count; i++)
            {
                WorkTabLayoutColumn column = columns[i];
                WorkGridAnimatedColumnGeometry geometry =
                    WorkGridInteractionGeometry.GetAnimatedColumn(column);
                var columnRect = new Rect(
                    geometry.BodyContentX,
                    0f,
                    geometry.Width,
                    totalHeight);
                if (!Mouse.IsOver(columnRect))
                {
                    continue;
                }

                hoveredColumn = column;
                hoveredWorkType = column.Column?.workType;
                return;
            }
        }

        private static void DrawPawnRowHighlights(
            List<RowDescriptor> rowDescriptors, float totalWidth,
            WorkGridGeometrySnapshot rowGeometry, WorkGridIndexRange visibleRows,
            Pawn highlightedPawn, bool timePriorityOwnsMouse, bool floatMenuOpen)
        {
            float currentY = 0f;
            for (int i = visibleRows.Start; i < visibleRows.EndExclusive; i++)
            {
                if (rowGeometry != null)
                {
                    currentY = rowGeometry.Rows[i].OffsetY;
                }

                var descriptor = rowDescriptors[i];
                Rect rowRect = new Rect(0f, currentY, totalWidth, descriptor.Height);

                bool isFloatMenuPawn = descriptor.IsPawn &&
                    highlightedPawn != null &&
                    descriptor.Pawn == highlightedPawn &&
                    BWTWorkTabEffectiveSettings.GetBool(SettingIDs.HighlightsFloatMenu);

                if (isFloatMenuPawn)
                {
                    HighlightDrawer.DrawHighlight(rowRect, HighlightDrawer.GetFloatMenuColor());
                }

                if (BWTWorkTabEffectiveSettings.GetBool(SettingIDs.HighlightsHover) &&
                    !timePriorityOwnsMouse &&
                    !floatMenuOpen &&
                    Mouse.IsOver(rowRect))
                {
                    HighlightDrawer.DrawHighlight(rowRect, HighlightDrawer.GetRowHoverColor());
                }
                else if (!isFloatMenuPawn &&
                         descriptor.IsPawn &&
                         Find.Selector.IsSelected(descriptor.Pawn) &&
                         BWTWorkTabEffectiveSettings.GetBool(SettingIDs.HighlightsSelected))
                {
                    HighlightDrawer.DrawHighlight(rowRect, HighlightDrawer.GetSelectedPawnColor());
                }

                if (rowGeometry == null)
                {
                    currentY += descriptor.Height;
                }
            }
        }

        private static void DrawDividerHighlights(
            List<RowDescriptor> rowDescriptors, float totalWidth,
            WorkGridGeometrySnapshot rowGeometry, WorkGridIndexRange visibleRows,
            bool timePriorityOwnsMouse, bool floatMenuOpen)
        {
            if (!BWTWorkTabEffectiveSettings.GetBool("dividers.highlight") ||
                !BWTWorkTabEffectiveSettings.GetBool(SettingIDs.FeaturesDividers))
            {
                return;
            }

            float currentY = 0f;
            for (int i = visibleRows.Start; i < visibleRows.EndExclusive; i++)
            {
                if (rowGeometry != null)
                {
                    currentY = rowGeometry.Rows[i].OffsetY;
                }

                RowDescriptor descriptor = rowDescriptors[i];
                Rect rowRect = new Rect(0f, currentY, totalWidth, descriptor.Height);
                if (descriptor.IsDivider &&
                    !timePriorityOwnsMouse &&
                    !floatMenuOpen &&
                    Mouse.IsOver(rowRect))
                {
                    HighlightDrawer.DrawHighlight(rowRect, HighlightDrawer.GetRowHoverColor());
                }

                if (rowGeometry == null)
                {
                    currentY += descriptor.Height;
                }
            }
        }

        private static void DrawColumnHighlights(
            IReadOnlyList<WorkTabLayoutColumn> columns, float totalHeight,
            WorkTypeDef hoveredWorkType, List<WorkTypeDef> cachedSimilarWorktypes,
            WorkTypeDef highlightedWorkType, WorkGiverDef highlightedWorkGiver,
            bool timePriorityOwnsMouse, bool floatMenuOpen)
        {
            for (int i = 0; i < columns.Count; i++)
            {
                WorkTabLayoutColumn column = columns[i];
                WorkGridAnimatedColumnGeometry geometry =
                    WorkGridInteractionGeometry.GetAnimatedColumn(column);
                Rect columnRect = new Rect(
                    geometry.BodyContentX,
                    0f,
                    geometry.Width,
                    totalHeight);
                bool isWorkColumn = WorkTabColumnHighlightUtility.IsHighlightableWorkColumn(column);
                bool isFloatMenuColumn = isWorkColumn &&
                    IsColumnHighlightedByFloatMenu(column, highlightedWorkType, highlightedWorkGiver);
                bool isTimePrioritySourceColumn = isWorkColumn &&
                    TimePriorityScheduleEditor.ShouldHighlightSourceColumn(column);

                if (isFloatMenuColumn && BWTWorkTabEffectiveSettings.GetBool(SettingIDs.HighlightsFloatMenu))
                {
                    HighlightDrawer.DrawHighlight(columnRect, HighlightDrawer.GetFloatMenuColor());
                }

                if (isTimePrioritySourceColumn)
                {
                    HighlightDrawer.DrawHighlight(columnRect, HighlightDrawer.GetColumnHoverColor());
                }
                else if (isWorkColumn &&
                         BWTWorkTabEffectiveSettings.GetBool(SettingIDs.HighlightsHover) &&
                         !timePriorityOwnsMouse &&
                         !floatMenuOpen &&
                         hoveredWorkType != null &&
                         hoveredWorkType == column.Column.workType)
                {
                    HighlightDrawer.DrawHighlight(columnRect, HighlightDrawer.GetColumnHoverColor());
                }
                else if (!isFloatMenuColumn &&
                         isWorkColumn &&
                         BWTWorkTabEffectiveSettings.GetBool(SettingIDs.HighlightsSimilar) &&
                         cachedSimilarWorktypes != null &&
                         cachedSimilarWorktypes.Contains(column.Column.workType))
                {
                    HighlightDrawer.DrawHighlight(columnRect, HighlightDrawer.GetSimilarWorktypeColor());
                }
            }
        }

        private void DrawPreviewInspectionHighlights(
            List<RowDescriptor> rowDescriptors,
            IReadOnlyList<WorkTabLayoutColumn> columns,
            float totalWidth,
            WorkGridGeometrySnapshot rowGeometry,
            WorkGridIndexRange visibleRows,
            int layoutRevision,
            float horizontalScrollX,
            float horizontalViewportWidth,
            IWorkGridPreviewPort preview)
        {
            if (preview?.InspectionHighlightsEnabled != true ||
                preview?.IsInspectionActive != true)
            {
                return;
            }

            float opacity = Mathf.Clamp01(preview.InspectionOpacity);

            if (preview.HasInspectionRowLevelChanges)
            {
                DrawPreviewInspectionRows(
                    rowDescriptors,
                    totalWidth,
                    rowGeometry,
                    visibleRows,
                    preview,
                    opacity);
            }

            if (!preview.HasInspectionCellTargets)
            {
                // Membership-only and presentation-only changes are rendered
                // by their own paths (or have no grid visual). Do not walk the
                // body columns for them.
                return;
            }

            EnsureInspectionColumnBindings(columns, layoutRevision);
            if (_inspectionColumnBindings.Count == 0)
            {
                return;
            }

            IReadOnlyList<WorkGridInspectionTarget> targets = preview.InspectionTargets;
            if (targets == null || targets.Count == 0)
            {
                return;
            }

            PrepareVisibleInspectionRows(rowDescriptors, rowGeometry, visibleRows);
            CollectInspectionTargets(
                targets, columns, horizontalScrollX, horizontalViewportWidth);
            DrawInspectionCells(
                rowDescriptors, columns, totalWidth, visibleRows, opacity);
        }

        private void PrepareVisibleInspectionRows(
            List<RowDescriptor> rowDescriptors,
            WorkGridGeometrySnapshot rowGeometry,
            WorkGridIndexRange visibleRows)
        {
            _inspectionVisibleRows.Clear();
            _inspectionVisiblePawnRows.Clear();
            _inspectionVisibleRowOffsets.Clear();
            _inspectionGlobalColumns.Clear();
            _inspectionCellMasks.Clear();
            float currentY = rowGeometry != null && visibleRows.Start < rowGeometry.Rows.Count
                ? rowGeometry.Rows[visibleRows.Start].OffsetY
                : 0f;
            for (int rowIndex = visibleRows.Start; rowIndex < visibleRows.EndExclusive; rowIndex++)
            {
                if (rowGeometry != null)
                {
                    currentY = rowGeometry.Rows[rowIndex].OffsetY;
                }

                _inspectionVisibleRowOffsets[rowIndex] = currentY;
                Pawn pawn = rowDescriptors[rowIndex]?.Pawn;
                if (pawn != null && pawn.thingIDNumber > 0)
                {
                    _inspectionVisibleRows[pawn.thingIDNumber] = rowIndex;
                    _inspectionVisiblePawnRows.Add(rowIndex);
                }
                if (rowGeometry == null)
                {
                    currentY += rowDescriptors[rowIndex]?.Height ?? 0f;
                }
            }
        }

        private void CollectInspectionTargets(
            IReadOnlyList<WorkGridInspectionTarget> targets,
            IReadOnlyList<WorkTabLayoutColumn> columns,
            float horizontalScrollX, float horizontalViewportWidth)
        {
            for (int targetIndex = 0; targetIndex < targets.Count; targetIndex++)
            {
                WorkGridInspectionTarget target = targets[targetIndex];
                IReadOnlyList<int> matchingColumns = GetInspectionColumns(target);
                WorkGridInspectionCellKind kind = GetInspectionCellKind(target.Kind);
                if (matchingColumns.Count == 0 || kind == WorkGridInspectionCellKind.None)
                {
                    continue;
                }

                if (target.IsGlobal)
                {
                    for (int columnIndex = 0; columnIndex < matchingColumns.Count; columnIndex++)
                    {
                        int index = matchingColumns[columnIndex];
                        if (index < 0 || index >= columns.Count ||
                            !IsInspectionColumnVisible(
                                columns[index], horizontalScrollX, horizontalViewportWidth))
                        {
                            continue;
                        }

                        WorkGridInspectionCellKind existing;
                        _inspectionGlobalColumns.TryGetValue(index, out existing);
                        _inspectionGlobalColumns[index] = existing | kind;
                    }
                }
                else if (_inspectionVisibleRows.TryGetValue(target.PawnId, out int rowIndex))
                {
                    AddInspectionColumnsForRow(
                        rowIndex,
                        matchingColumns,
                        kind,
                        columns,
                        horizontalScrollX,
                        horizontalViewportWidth);
                }
            }

            foreach (KeyValuePair<int, WorkGridInspectionCellKind> globalColumn in _inspectionGlobalColumns)
            {
                for (int rowIndex = 0; rowIndex < _inspectionVisiblePawnRows.Count; rowIndex++)
                {
                    _inspectionCellMasks.Add(
                        _inspectionVisiblePawnRows[rowIndex],
                        globalColumn.Key,
                        globalColumn.Value);
                }
            }
        }

        private void DrawInspectionCells(
            List<RowDescriptor> rowDescriptors, IReadOnlyList<WorkTabLayoutColumn> columns,
            float totalWidth, WorkGridIndexRange visibleRows, float opacity)
        {
            foreach (KeyValuePair<WorkGridInspectionCellKey, WorkGridInspectionCellKind> cell in
                     _inspectionCellMasks.Entries)
            {
                int rowIndex = cell.Key.RowIndex;
                int columnIndex = cell.Key.ColumnIndex;
                if (!_inspectionVisibleRowOffsets.TryGetValue(rowIndex, out float rowY) ||
                    rowIndex < visibleRows.Start || rowIndex >= visibleRows.EndExclusive ||
                    rowIndex >= rowDescriptors.Count || columnIndex < 0 ||
                    columnIndex >= columns.Count)
                {
                    continue;
                }

                RowDescriptor descriptor = rowDescriptors[rowIndex];
                if (descriptor?.Pawn == null)
                {
                    continue;
                }

                Rect cellRect = WorkGridInteractionGeometry.GetAnimatedBodyContentRect(
                    columns[columnIndex],
                    new Rect(0f, rowY, totalWidth, descriptor.Height));
                DrawInspectionCell(
                    cellRect,
                    _inspectionColumnBindings[columnIndex].IsExpandBesideChild,
                    cell.Value,
                    opacity);
            }
        }

        private void AddInspectionColumnsForRow(
            int rowIndex,
            IReadOnlyList<int> matchingColumns,
            WorkGridInspectionCellKind kind,
            IReadOnlyList<WorkTabLayoutColumn> columns,
            float horizontalScrollX,
            float horizontalViewportWidth)
        {
            for (int columnIndex = 0; columnIndex < matchingColumns.Count; columnIndex++)
            {
                AddInspectionCell(
                    rowIndex,
                    matchingColumns[columnIndex],
                    kind,
                    columns,
                    horizontalScrollX,
                    horizontalViewportWidth);
            }
        }

        private void AddInspectionCell(
            int rowIndex,
            int columnIndex,
            WorkGridInspectionCellKind kind,
            IReadOnlyList<WorkTabLayoutColumn> columns,
            float horizontalScrollX,
            float horizontalViewportWidth)
        {
            if (columnIndex < 0 || columnIndex >= _inspectionColumnBindings.Count ||
                columnIndex >= columns.Count ||
                !IsInspectionColumnVisible(
                    columns[columnIndex],
                    horizontalScrollX,
                    horizontalViewportWidth))
            {
                return;
            }

            _inspectionCellMasks.Add(rowIndex, columnIndex, kind);
        }

        private IReadOnlyList<int> GetInspectionColumns(WorkGridInspectionTarget target)
        {
            switch (target.Kind)
            {
                case WorkGridInspectionTargetKind.ParentPriority:
                    return _inspectionColumnIndex.GetParentColumns(target.WorkType);
                case WorkGridInspectionTargetKind.SpecificPriority:
                    return _inspectionColumnIndex.GetSpecificColumns(target.WorkType, target.WorkGiver);
                case WorkGridInspectionTargetKind.Schedule:
                    if (!target.IsSpecificSchedule)
                    {
                        return _inspectionColumnIndex.GetParentColumns(target.WorkType);
                    }
                    return _inspectionColumnIndex.GetSpecificColumns(target.WorkType, target.WorkGiver);
                case WorkGridInspectionTargetKind.Ordering:
                    return _inspectionColumnIndex.GetOrderingColumns(target.WorkType);
                default:
                    return new int[0];
            }
        }

        private static WorkGridInspectionCellKind GetInspectionCellKind(
            WorkGridInspectionTargetKind kind)
        {
            switch (kind)
            {
                case WorkGridInspectionTargetKind.ParentPriority:
                    return WorkGridInspectionCellKind.ParentPriority;
                case WorkGridInspectionTargetKind.SpecificPriority:
                    return WorkGridInspectionCellKind.SpecificPriority;
                case WorkGridInspectionTargetKind.Schedule:
                    return WorkGridInspectionCellKind.Schedule;
                case WorkGridInspectionTargetKind.Ordering:
                    return WorkGridInspectionCellKind.Ordering;
                default:
                    return WorkGridInspectionCellKind.None;
            }
        }

        private static bool IsInspectionColumnVisible(
            WorkTabLayoutColumn column,
            float horizontalScrollX,
            float horizontalViewportWidth)
        {
            if (horizontalViewportWidth <= 0f)
            {
                return true;
            }

            WorkGridAnimatedColumnGeometry geometry =
                WorkGridInteractionGeometry.GetAnimatedColumn(column);
            float visibleLeft = horizontalScrollX - HorizontalCullBuffer;
            float visibleRight = horizontalScrollX + horizontalViewportWidth + HorizontalCullBuffer;
            return geometry.BodyContentX + geometry.Width >= visibleLeft &&
                geometry.BodyContentX <= visibleRight;
        }

        private static void DrawPreviewInspectionRows(
            List<RowDescriptor> rowDescriptors,
            float totalWidth,
            WorkGridGeometrySnapshot rowGeometry,
            WorkGridIndexRange visibleRows,
            IWorkGridPreviewPort preview,
            float opacity)
        {
            float currentY = 0f;
            for (int rowIndex = visibleRows.Start; rowIndex < visibleRows.EndExclusive; rowIndex++)
            {
                if (rowGeometry != null)
                {
                    currentY = rowGeometry.Rows[rowIndex].OffsetY;
                }

                RowDescriptor descriptor = rowDescriptors[rowIndex];
                if (descriptor?.Pawn != null &&
                    preview.IsInspectionRowLevelChanged(descriptor.Pawn))
                {
                    HighlightDrawer.DrawHighlight(
                        new Rect(0f, currentY, totalWidth, descriptor.Height),
                        ApplyPreviewInspectionOpacity(
                            new Color(0.34f, 0.65f, 0.62f, 0.18f),
                            opacity));
                }

                if (rowGeometry == null)
                {
                    currentY += descriptor?.Height ?? 0f;
                }
            }
        }

        private void EnsureInspectionColumnBindings(
            IReadOnlyList<WorkTabLayoutColumn> columns,
            int layoutRevision)
        {
            int subWorkRevision = SubWorkDrilldownState.LayoutSignature;
            if (ReferenceEquals(_inspectionBindingColumns, columns) &&
                _inspectionBindingLayoutRevision == layoutRevision &&
                _inspectionBindingSubWorkRevision == subWorkRevision)
            {
                return;
            }

            _inspectionColumnBindings.Clear();
            _inspectionColumnIndex.Clear();
            if (columns == null)
            {
                _inspectionBindingColumns = columns;
                _inspectionBindingLayoutRevision = layoutRevision;
                _inspectionBindingSubWorkRevision = subWorkRevision;
                return;
            }

            for (int i = 0; i < columns.Count; i++)
            {
                WorkTabLayoutColumn column = columns[i];
                WorkTypeDef workType = column.SubWorkParent ?? column.Column?.workType;
                WorkGiverDef workGiver = column.SubWorkGiver;
                if (workType == null || workGiver == null)
                {
                    WorkGiver resolvedWorkGiver;
                    WorkTypeDef resolvedParent;
                    if (SubWorkDrilldownState.TryGetWorkGiverForColumn(
                            column,
                            out resolvedWorkGiver,
                            out resolvedParent,
                            out _))
                    {
                        workGiver = resolvedWorkGiver?.def;
                        workType = resolvedParent ?? workType;
                    }
                }

                bool isPriorityCell = column.Column?.Worker is PawnColumnWorker_WorkPriority;
                _inspectionColumnBindings.Add(new InspectionColumnBinding(
                    workType,
                    workGiver,
                    column.IsExpandBesideChild,
                    isPriorityCell));
                _inspectionColumnIndex.Add(
                    i,
                    workType?.defName,
                    workGiver?.defName,
                    isPriorityCell);
            }

            _inspectionBindingColumns = columns;
            _inspectionBindingLayoutRevision = layoutRevision;
            _inspectionBindingSubWorkRevision = subWorkRevision;
        }

        private static void DrawInspectionCell(
            Rect cellRect,
            bool isExpandBesideChild,
            WorkGridInspectionCellKind kind,
            float opacity)
        {
            Rect priorityRect = WorkPriorityCellGeometry.GetDrawnPriorityBoxRect(
                cellRect,
                isExpandBesideChild);
            if ((kind & WorkGridInspectionCellKind.ParentPriority) != 0)
            {
                HighlightDrawer.DrawHighlight(
                    priorityRect,
                    ApplyPreviewInspectionOpacity(
                        new Color(0.30f, 0.75f, 0.68f, 0.32f),
                        opacity));
            }
            if ((kind & WorkGridInspectionCellKind.SpecificPriority) != 0)
            {
                Rect specificRect = priorityRect.ContractedBy(2f);
                if (specificRect.width > 0f && specificRect.height > 0f)
                {
                    HighlightDrawer.DrawHighlight(
                        specificRect,
                        ApplyPreviewInspectionOpacity(
                            new Color(0.45f, 0.58f, 0.92f, 0.34f),
                            opacity));
                }
            }
            if ((kind & WorkGridInspectionCellKind.Schedule) != 0)
            {
                DrawInspectionStripe(
                    cellRect,
                    ApplyPreviewInspectionOpacity(
                        new Color(0.95f, 0.70f, 0.25f, 0.88f),
                        opacity),
                    right: false);
            }
            if ((kind & WorkGridInspectionCellKind.Ordering) != 0)
            {
                DrawInspectionStripe(
                    cellRect,
                    ApplyPreviewInspectionOpacity(
                        new Color(0.72f, 0.46f, 0.90f, 0.88f),
                        opacity),
                    right: true);
            }
        }

        private static Color ApplyPreviewInspectionOpacity(Color color, float opacity)
        {
            color.a *= Mathf.Clamp01(opacity);
            return color;
        }

        private static void DrawInspectionStripe(Rect cellRect, Color color, bool right)
        {
            Rect stripe = new Rect(
                right ? cellRect.xMax - 4f : cellRect.xMin + 1f,
                cellRect.yMin + 1f,
                Mathf.Min(3f, Mathf.Max(0f, cellRect.width - 2f)),
                Mathf.Max(0f, cellRect.height - 2f));
            if (stripe.width <= 0f || stripe.height <= 0f)
            {
                return;
            }

            Widgets.DrawBoxSolid(stripe, color);
        }

        private static bool IsColumnHighlightedByFloatMenu(
            WorkTabLayoutColumn column,
            WorkTypeDef highlightedWorkType,
            WorkGiverDef highlightedWorkGiver)
        {
            if (highlightedWorkType == null || !WorkTabColumnHighlightUtility.IsHighlightableWorkColumn(column))
            {
                return false;
            }

            if (highlightedWorkGiver != null)
            {
                return SubWorkDrilldownState.TryGetWorkGiverForColumn(
                           column,
                           out var workGiver,
                           out var parentWorkType,
                           out _) &&
                       parentWorkType == highlightedWorkType &&
                       workGiver?.def == highlightedWorkGiver;
            }

            if (column.Column?.workType == null)
            {
                return false;
            }

            return column.Column.workType == highlightedWorkType;
        }

        private static void DrawAllRowContent(
            PawnTable table,
            List<RowDescriptor> rowDescriptors,
            IReadOnlyList<WorkTabLayoutColumn> columns,
            float viewWidth,
            WorkTabLayoutColumn? nameColumn,
            IWorkGridSnapshotLayer snapshotLayer,
            WorkGridGeometrySnapshot rowGeometry,
            WorkGridIndexRange visibleRows,
            WorkGridIndexRange visibleColumns)
        {
            float currentY = 0f;
            for (int i = visibleRows.Start; i < visibleRows.EndExclusive; i++)
            {
                if (rowGeometry != null)
                {
                    currentY = rowGeometry.Rows[i].OffsetY;
                }

                var descriptor = rowDescriptors[i];
                Rect rowRect = new Rect(0f, currentY, viewWidth, descriptor.Height);
                DrawSingleRowContent(
                    table,
                    descriptor,
                    columns,
                    rowRect,
                    nameColumn,
                    i,
                    snapshotLayer,
                    visibleColumns);
                if (rowGeometry == null)
                {
                    currentY += descriptor.Height;
                }
            }
        }

        private static void DrawSingleRowContent(
            PawnTable table,
            RowDescriptor descriptor,
            IReadOnlyList<WorkTabLayoutColumn> columns,
            Rect rowRect,
            WorkTabLayoutColumn? nameColumn,
            int rowIndex,
            IWorkGridSnapshotLayer snapshotLayer,
            WorkGridIndexRange visibleColumns)
        {
            if (descriptor.IsPawn)
            {
                if (SpineTiming.Enabled)
                {
                    SpineTiming.Time("WorkTab.Rows.DrawPawnRowContent", () => DrawPawnRowContent(
                        table, descriptor, columns, rowRect, rowIndex, snapshotLayer, visibleColumns));
                }
                else
                {
                    DrawPawnRowContent(
                        table, descriptor, columns, rowRect, rowIndex, snapshotLayer, visibleColumns);
                }
            }
            else if (descriptor.IsDivider)
            {
                if (SpineTiming.Enabled)
                {
                    SpineTiming.Time("WorkTab.Rows.DrawDividerRowContent", () => DrawDividerRowContent(descriptor, rowRect, nameColumn, rowIndex, snapshotLayer));
                }
                else
                {
                    DrawDividerRowContent(descriptor, rowRect, nameColumn, rowIndex, snapshotLayer);
                }
            }
        }

        private static void DrawPawnRowContent(
            PawnTable table,
            RowDescriptor descriptor,
            IReadOnlyList<WorkTabLayoutColumn> columns,
            Rect rowRect,
            int rowIndex,
            IWorkGridSnapshotLayer snapshotLayer,
            WorkGridIndexRange visibleColumns)
        {
            if (rowRect.height <= 0.5f)
            {
                return;
            }

            if (rowRect.height < MinimumPawnRenderHeight - 0.5f)
            {
                GUI.BeginGroup(rowRect);
                try
                {
                    Rect clippedRowRect = new Rect(0f, 0f, rowRect.width, MinimumPawnRenderHeight);
                    DrawPawnRowContentUnclipped(
                        table, descriptor, columns, clippedRowRect, rowIndex,
                        snapshotLayer, visibleColumns);
                }
                finally
                {
                    GUI.EndGroup();
                }

                return;
            }

            DrawPawnRowContentUnclipped(
                table, descriptor, columns, rowRect, rowIndex,
                snapshotLayer, visibleColumns);
        }

        private static void DrawPawnRowContentUnclipped(
            PawnTable table,
            RowDescriptor descriptor,
            IReadOnlyList<WorkTabLayoutColumn> columns,
            Rect rowRect,
            int rowIndex,
            IWorkGridSnapshotLayer snapshotLayer,
            WorkGridIndexRange visibleColumns)
        {
            if (snapshotLayer == null ||
                !snapshotLayer.TryOwnRowBackground(rowIndex, rowRect))
            {
                DrawRowBackground(descriptor.Pawn, null, rowRect);
            }

            DrawPawnRow(
                table, descriptor.Pawn, rowRect, columns, rowIndex,
                snapshotLayer, visibleColumns);
            DrawPawnRowOverlay(descriptor.Pawn, rowRect);
        }

        private static void DrawDividerRowContent(
            RowDescriptor descriptor,
            Rect rowRect,
            WorkTabLayoutColumn? nameColumn,
            int rowIndex,
            IWorkGridSnapshotLayer snapshotLayer)
        {
            if (snapshotLayer == null ||
                !snapshotLayer.TryOwnRowBackground(rowIndex, rowRect))
            {
                DrawRowBackground(null, descriptor.Divider, rowRect);
            }

            if (nameColumn.HasValue)
            {
                DrawDividerRow(descriptor.Divider, rowRect, nameColumn.Value);
            }
        }

        private static void DrawRowSeparators(
            List<RowDescriptor> rowDescriptors,
            float viewWidth,
            WorkGridGeometrySnapshot rowGeometry,
            WorkGridIndexRange visibleRows)
        {
            float currentY = 0f;

            GUI.color = new Color(1f, 1f, 1f, 0.12f);
            for (int i = visibleRows.Start; i < visibleRows.EndExclusive; i++)
            {
                if (i >= rowDescriptors.Count - 1)
                {
                    continue;
                }

                if (rowGeometry != null)
                {
                    currentY = rowGeometry.Rows[i].OffsetY;
                }

                var descriptor = rowDescriptors[i];
                currentY += descriptor.Height;
                Widgets.DrawLineHorizontal(0f, currentY - 1f, viewWidth);
            }

            GUI.color = Color.white;
        }

        private static void DrawRowBackground(Pawn pawn, PawnDivider divider, Rect rect)
        {
            if (pawn != null &&
                PawnOrganizer.API.PawnColorDatabase.TryGetColor(pawn, out var pawnColor) &&
                pawnColor.a > 0f)
            {
                var overlay = new Color(
                    pawnColor.r,
                    pawnColor.g,
                    pawnColor.b,
                    Mathf.Clamp(pawnColor.a, 0.08f, 0.6f));
                Widgets.DrawBoxSolid(rect, overlay);
            }
            else if (divider != null)
            {
                var settings = BetterWorkTabMod.Settings;
                var dividerColor = divider.DividerColor;
                if (!BWTWorkTabEffectiveSettings.GetBool(SettingIDs.DividersCustomColors))
                {
                    dividerColor = Color.gray;
                }

                float minAlpha = settings?.dividerMinAlpha ?? 0.35f;
                dividerColor.a = Mathf.Max(dividerColor.a, minAlpha);
                if (divider.IsCollapsed)
                {
                    dividerColor.a = Mathf.Clamp01(dividerColor.a * 0.6f);
                }

                Widgets.DrawBoxSolid(rect, dividerColor);
            }
        }

        private static WorkTabLayoutColumn? FindNameColumn(IReadOnlyList<WorkTabLayoutColumn> columns)
        {
            for (int i = 0; i < columns.Count; i++)
            {
                if (columns[i].Column?.Worker is PawnColumnWorker_Label)
                {
                    return columns[i];
                }
            }

            return null;
        }

        private static void DrawDividerRow(
            PawnDivider divider,
            Rect rowRect,
            WorkTabLayoutColumn nameColumn)
        {
            Rect cellRect = WorkGridInteractionGeometry.GetAnimatedBodyContentRect(
                nameColumn,
                rowRect);
            DrawDividerToggle(divider, cellRect);
            DrawDividerLabel(divider, cellRect);
        }

        private static void DrawDividerToggle(PawnDivider divider, Rect labelCellRect)
        {
            var settings = BetterWorkTabMod.Settings;
            if (!BWTWorkTabEffectiveSettings.GetBool(SettingIDs.DividersCollapse) ||
                TimePriorityScheduleEditor.IsTransientDivider(divider))
            {
                return;
            }

            Rect arrowRect = new Rect(
                labelCellRect.xMin + 6f,
                labelCellRect.y + (labelCellRect.height - 16f) / 2f,
                18f,
                16f);
            string arrowChar = divider.IsCollapsed ? "▶" : "▼";
            if (Widgets.ButtonInvisible(arrowRect))
            {
                ToggleDividerCollapsed(divider);

                if (MultiplayerBridge.Active)
                {
                    LayoutSharingManager.NotifyLayoutChanged();
                }
            }

            var originalAnchor = Text.Anchor;
            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(arrowRect, arrowChar);
            Text.Anchor = originalAnchor;
            TooltipHandler.TipRegion(
                arrowRect,
                divider.IsCollapsed
                    ? "BWT_Divider_ExpandSection".Translate()
                    : "BWT_Divider_CollapseSection".Translate());
        }

        private static void ToggleDividerCollapsed(PawnDivider divider)
        {
            if (divider == null)
            {
                return;
            }

            var settings = BetterWorkTabMod.Settings;
            if (!BWTWorkTabEffectiveSettings.GetBool(SettingIDs.FeaturesDividers) ||
                !BWTWorkTabEffectiveSettings.GetBool(SettingIDs.DividersCollapse))
            {
                return;
            }

            divider.IsCollapsed = !divider.IsCollapsed;
            DividerCollapseAnimationState.Start(divider, divider.IsCollapsed);
            MainTabWindowUtility.NotifyAllPawnTables_PawnsChanged();
            SoundDefOf.Tick_Tiny.PlayOneShotOnCamera();
        }

        private static void DrawPawnRow(
            PawnTable table,
            Pawn pawn,
            Rect rowRect,
            IReadOnlyList<WorkTabLayoutColumn> columns,
            int rowIndex,
            IWorkGridSnapshotLayer snapshotLayer,
            WorkGridIndexRange visibleColumns)
        {
            bool scheduleOpen = FluffyTimeScheduleAssigner.IsOpen;
            if (TryDrawPreparedPawnRow(
                    table, pawn, rowRect, columns, rowIndex, snapshotLayer, scheduleOpen))
            {
                return;
            }

            DrawDirectPawnRow(
                table, pawn, rowRect, columns, rowIndex, snapshotLayer,
                visibleColumns, scheduleOpen);
        }

        private static bool TryDrawPreparedPawnRow(
            PawnTable table, Pawn pawn, Rect rowRect,
            IReadOnlyList<WorkTabLayoutColumn> columns, int rowIndex,
            IWorkGridSnapshotLayer snapshotLayer, bool scheduleOpen)
        {
            if (Event.current.type != EventType.Repaint ||
                !(snapshotLayer is IPreparedWorkGridRowLayer preparedLayer) ||
                !preparedLayer.TryGetPreparedRow(rowIndex, rowRect, out PreparedWorkRowPacket packet))
            {
                return false;
            }

            WorkTypeDef expandedParentPriorityWorkType = null;
            int expandedParentPriority = WorkPrioritySystem.DisabledPriority;
            for (int commandIndex = 0; commandIndex < packet.Commands.Length; commandIndex++)
            {
                PreparedWorkRowCommand command = packet.Commands[commandIndex];
                if (command.Kind == PreparedWorkRowCommandKind.RetainedRun)
                {
                    preparedLayer.DrawPreparedRun(packet, command.Index, rowRect.y);
                    continue;
                }

                if (command.Kind == PreparedWorkRowCommandKind.PreparedPawnLabel &&
                    preparedLayer.DrawPreparedPawnLabel(packet, pawn, rowRect.y))
                {
                    continue;
                }

                if (command.Kind == PreparedWorkRowCommandKind.PreparedCopyPaste)
                {
                    preparedLayer.DrawPreparedCopyPaste(
                        command.Index,
                        pawn,
                        rowRect.y);
                    continue;
                }

                int columnIndex = command.Index;
                WorkTabLayoutColumn column = columns[columnIndex];
                Rect cellRect = WorkGridInteractionGeometry.GetAnimatedBodyContentRect(
                    column,
                    rowRect);
                DrawNativePawnCell(
                    table, pawn, column, cellRect, scheduleOpen,
                    ref expandedParentPriorityWorkType,
                    ref expandedParentPriority);
            }

            return true;
        }

        private static void DrawDirectPawnRow(
            PawnTable table, Pawn pawn, Rect rowRect,
            IReadOnlyList<WorkTabLayoutColumn> columns, int rowIndex,
            IWorkGridSnapshotLayer snapshotLayer, WorkGridIndexRange visibleColumns,
            bool scheduleOpen)
        {
            WorkTypeDef expandedParentPriorityWorkType = null;
            int expandedParentPriority = WorkPrioritySystem.DisabledPriority;
            snapshotLayer?.BeginRow();
            try
            {
                for (int columnIndex = visibleColumns.Start;
                     columnIndex < visibleColumns.EndExclusive;
                     columnIndex++)
                {
                    WorkTabLayoutColumn column = columns[columnIndex];
                    if (snapshotLayer != null && !snapshotLayer.ShouldVisitCell(rowIndex, columnIndex))
                    {
                        continue;
                    }

                    Rect cellRect = WorkGridInteractionGeometry.GetAnimatedBodyContentRect(
                        column,
                        rowRect);

                    if (snapshotLayer != null && snapshotLayer.TryDrawCell(rowIndex, columnIndex, cellRect))
                    {
                        continue;
                    }

                    DrawNativePawnCell(
                        table,
                        pawn,
                        column,
                        cellRect,
                        scheduleOpen,
                        ref expandedParentPriorityWorkType,
                        ref expandedParentPriority);
                }
            }
            finally
            {
                snapshotLayer?.EndRow();
            }
        }

        private static void DrawNativePawnCell(
            PawnTable table,
            Pawn pawn,
            WorkTabLayoutColumn column,
            Rect cellRect,
            bool scheduleOpen,
            ref WorkTypeDef expandedParentPriorityWorkType,
            ref int expandedParentPriority)
        {
            // BWT still publishes active sub-work geometry and owns its header labels,
            // but mixed mode lets Sleek draw and edit its per-job value in this cell.
            if (WorkTabEffectiveStateRuntime.IsPreviewActive &&
                SleekWorkTabGateway.BetterWorkTabHostsSleek &&
                SubWorkDrilldownState.TryGetWorkGiverForColumn(
                    column,
                    out _,
                    out _,
                    out _))
            {
                WorkTabEffectiveStateRuntime.ReportBlocked(
                    WorkTabEffectiveStateDimension.SpecificJobOverride,
                    "BWT_Preview_SleekCellUnavailable".Translate());
                return;
            }

            // The optimized layer owns this cell when it has a completed snapshot.
            // Reaching this branch means the native live path owns the cell.
            if (column.IsExpandBesideChild &&
                SubWorkDrilldownState.TryGetWorkGiverForColumn(
                    column,
                    out WorkGiver expandedWorkGiver,
                    out WorkTypeDef expandedParentWorkType,
                    out _))
            {
                Rect priorityBoxRect =
                    WorkPriorityCellGeometry.GetFluffyStyleSubWorkPriorityBoxRect(cellRect);
                if (expandedParentPriorityWorkType != expandedParentWorkType)
                {
                    expandedParentPriorityWorkType = expandedParentWorkType;
                    expandedParentPriority = ParentPriorityRead.GetObserved(
                        pawn,
                        expandedParentWorkType);
                }

                WorkGiverPriorityBoxRenderer.DrawPriorityBox(
                    expandedWorkGiver,
                    expandedParentWorkType,
                    pawn,
                    priorityBoxRect,
                    knownParentPriority: expandedParentPriority);
                return;
            }

            if (!WorkTabEffectiveStateRuntime.IsPreviewActive &&
                scheduleOpen &&
                !FluffyWorkTabGateway.IsFluffyWorkGiverColumn(column.Column) &&
                column.Column?.workType != null &&
                FluffyTimeScheduleAssigner.TryDrawWorkTypeCell(cellRect, pawn, column.Column.workType))
            {
                return;
            }

            column.Column.Worker.DoCell(cellRect, pawn, table);
        }

        private static WorkGridIndexRange ClampRange(WorkGridIndexRange range, int count)
        {
            int start = Math.Max(0, Math.Min(count, range.Start));
            long requestedEnd = (long)range.Start + range.Count;
            int end = requestedEnd <= start
                ? start
                : requestedEnd >= count
                    ? count
                    : (int)requestedEnd;
            return new WorkGridIndexRange(start, end - start);
        }

        private static void DrawPawnRowOverlay(Pawn pawn, Rect rowRect)
        {
            var settings = BetterWorkTabMod.Settings;
            if (pawn == null)
            {
                return;
            }

            if (RuleBuilderGateway.ShouldHighlightRuleBuilder2Pawn(pawn))
            {
                HighlightDrawer.DrawHighlight(rowRect, new Color(1f, 0.82f, 0.18f, 0.18f));
            }

            // The open 24-hour editor belongs to one pawn's row. Marking that row ties
            // the hours to a colonist using the Work tab's selected-row treatment.
            if (TimePriorityScheduleEditor.IsSchedulingPawn(pawn))
            {
                HighlightDrawer.DrawHighlight(rowRect, HighlightDrawer.GetSelectedPawnColor());
            }

            if (Find.Selector.IsSelected(pawn) && BWTWorkTabEffectiveSettings.GetBool(SettingIDs.HighlightsSelected))
            {
                HighlightDrawer.DrawHighlight(rowRect, HighlightDrawer.GetSelectedPawnColor());
            }

            if (pawn.Downed)
            {
                GUI.color = new Color(1f, 0f, 0f, 0.5f);
                Widgets.DrawLineHorizontal(rowRect.xMin, rowRect.center.y, rowRect.width);
                GUI.color = Color.white;
            }
        }

        private static void DrawDividerLabel(PawnDivider divider, Rect labelCellRect)
        {
            if (!divider.ShowLabel)
            {
                return;
            }

            var settings = BetterWorkTabMod.Settings;
            if (!BWTWorkTabEffectiveSettings.GetBool(SettingIDs.DividersLabels) || labelCellRect.height < 14f)
            {
                return;
            }

            var originalAnchor = Text.Anchor;
            var originalFont = Text.Font;
            var originalColor = GUI.color;
            bool originalWordWrap = Text.WordWrap;

            try
            {
                GUI.color = Spine.UI.TextColorHelper.GetContrastingTextColor(divider.DividerColor);
                Text.Anchor = TextAnchor.MiddleLeft;
                Text.Font = divider.LabelFont;

                bool hasCollapseToggle = BWTWorkTabEffectiveSettings.GetBool(SettingIDs.DividersCollapse) &&
                    !TimePriorityScheduleEditor.IsTransientDivider(divider);
                float indent = hasCollapseToggle ? 33f : 6f;
                labelCellRect.xMin += indent;

                if (labelCellRect.width > 4f)
                {
                    string label = divider.DividerName ?? "Divider";
                    Text.WordWrap = false;
                    Text.Font = SelectDividerLabelFont(label, labelCellRect, divider.LabelFont);
                    label = TrimDividerLabelToFit(label, labelCellRect);
                    Widgets.Label(labelCellRect, label);
                }
            }
            finally
            {
                Text.Anchor = originalAnchor;
                Text.Font = originalFont;
                GUI.color = originalColor;
                Text.WordWrap = originalWordWrap;
            }
        }

        private static GameFont SelectDividerLabelFont(string label, Rect rect, GameFont preferredFont)
        {
            GameFont originalFont = Text.Font;
            try
            {
                foreach (GameFont font in DividerLabelFontCandidates(preferredFont))
                {
                    Text.Font = font;
                    Vector2 size = Text.CalcSize(label);
                    if (size.x <= rect.width && size.y <= rect.height + 2f)
                    {
                        return font;
                    }
                }

                return GameFont.Tiny;
            }
            finally
            {
                Text.Font = originalFont;
            }
        }

        private static IEnumerable<GameFont> DividerLabelFontCandidates(GameFont preferredFont)
        {
            if (preferredFont == GameFont.Medium)
            {
                yield return GameFont.Medium;
                yield return GameFont.Small;
                yield return GameFont.Tiny;
                yield break;
            }

            if (preferredFont == GameFont.Small)
            {
                yield return GameFont.Small;
                yield return GameFont.Tiny;
                yield break;
            }

            yield return GameFont.Tiny;
        }

        private static string TrimDividerLabelToFit(string label, Rect rect)
        {
            if (string.IsNullOrEmpty(label) || Text.CalcSize(label).x <= rect.width)
            {
                return label;
            }

            const string suffix = "...";
            float suffixWidth = Text.CalcSize(suffix).x;
            if (suffixWidth >= rect.width)
            {
                return string.Empty;
            }

            int low = 0;
            int high = label.Length;
            while (low < high)
            {
                int mid = (low + high + 1) / 2;
                string candidate = label.Substring(0, mid) + suffix;
                if (Text.CalcSize(candidate).x <= rect.width)
                {
                    low = mid;
                }
                else
                {
                    high = mid - 1;
                }
            }

            return low <= 0 ? suffix : label.Substring(0, low) + suffix;
        }
    }
}
