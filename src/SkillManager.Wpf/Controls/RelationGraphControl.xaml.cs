using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using SkillManager.Core.Models;
using SkillManager.Wpf.ViewModels;

namespace SkillManager.Wpf.Controls;

public partial class RelationGraphControl : UserControl
{
    private const double InstalledNodeW = 152;
    private const double InstalledNodeH = 54;
    private const double MissingNodeW = 136;
    private const double MissingNodeH = 44;

    private IReadOnlyList<SkillItemViewModel> _skills = [];
    private IReadOnlyList<SkillItemViewModel> _allSkills = [];
    private SkillItemViewModel? _selectedSkill;

    // Preserved user-dragged node positions (in graph canvas coordinates)
    private readonly Dictionary<string, Point> _nodePositions = new(StringComparer.Ordinal);
    private bool _hasInitializedLayout;

    // Viewport right-click panning state
    private bool _isPanning;
    private Point _lastPanScreenPos;

    // Node left-click dragging state
    private string? _draggingNodeId;
    private SkillItemViewModel? _draggingSkill;
    private Point _dragStartViewportPos;
    private Point _dragNodeOrigin;
    private bool _didDragMove;

    public event Action<SkillItemViewModel>? NodeSelected;

    public RelationGraphControl()
    {
        InitializeComponent();
        SizeChanged += (_, _) =>
        {
            if (!_hasInitializedLayout && _skills.Count > 0)
            {
                RenderGraph();
            }
        };
    }

    public void UpdateGraph(
        IReadOnlyList<SkillItemViewModel> visibleSkills,
        IReadOnlyList<SkillItemViewModel> allSkills,
        SkillItemViewModel? selectedSkill)
    {
        _skills = visibleSkills;
        _allSkills = allSkills;
        _selectedSkill = selectedSkill;
        RenderGraph();
    }

    private void OnOptionChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        RenderGraph();
    }

    private void OnResetLayoutClick(object sender, RoutedEventArgs e)
    {
        _nodePositions.Clear();
        _hasInitializedLayout = false;
        PanTransform.X = 0;
        PanTransform.Y = 0;
        ZoomTransform.ScaleX = 1.0;
        ZoomTransform.ScaleY = 1.0;
        RenderGraph();
    }

    // ==================== RIGHT-CLICK PANNING (HIDE CURSOR) ====================

    private void OnViewportRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isPanning = true;
        _lastPanScreenPos = e.GetPosition(ViewportHost);
        Mouse.OverrideCursor = Cursors.None;
        ViewportHost.CaptureMouse();
        e.Handled = true;
    }

    private void OnViewportRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        EndPanning();
        e.Handled = true;
    }

    private void OnViewportLostMouseCapture(object sender, MouseEventArgs e)
    {
        EndPanning();
        _draggingNodeId = null;
        _draggingSkill = null;
    }

    private void EndPanning()
    {
        if (!_isPanning) return;
        _isPanning = false;
        Mouse.OverrideCursor = null;
        if (ViewportHost.IsMouseCaptured)
        {
            ViewportHost.ReleaseMouseCapture();
        }
    }

    private void OnViewportMouseMove(object sender, MouseEventArgs e)
    {
        if (_isPanning)
        {
            var current = e.GetPosition(ViewportHost);
            PanTransform.X += current.X - _lastPanScreenPos.X;
            PanTransform.Y += current.Y - _lastPanScreenPos.Y;
            _lastPanScreenPos = current;
            e.Handled = true;
            return;
        }

        if (_draggingNodeId != null)
        {
            var current = e.GetPosition(ViewportHost);
            var dx = current.X - _dragStartViewportPos.X;
            var dy = current.Y - _dragStartViewportPos.Y;

            if (!_didDragMove && (Math.Abs(dx) > 4 || Math.Abs(dy) > 4))
            {
                _didDragMove = true;
            }

            if (_didDragMove)
            {
                double scale = Math.Max(0.1, ZoomTransform.ScaleX);
                _nodePositions[_draggingNodeId] = new Point(_dragNodeOrigin.X + dx / scale, _dragNodeOrigin.Y + dy / scale);
                RenderGraph();
            }
            e.Handled = true;
        }
    }

    private void OnViewportLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_draggingNodeId == null) return;
        bool wasClick = !_didDragMove;
        var clickedSkill = _draggingSkill;
        _draggingNodeId = null;
        _draggingSkill = null;

        if (ViewportHost.IsMouseCaptured)
        {
            ViewportHost.ReleaseMouseCapture();
        }

        if (wasClick && clickedSkill != null)
        {
            NodeSelected?.Invoke(clickedSkill);
        }
        e.Handled = true;
    }

    private void OnViewportMouseWheel(object sender, MouseWheelEventArgs e)
    {
        var mousePos = e.GetPosition(ViewportHost);
        double zoomFactor = e.Delta > 0 ? 1.12 : (1.0 / 1.12);
        double newScale = Math.Clamp(ZoomTransform.ScaleX * zoomFactor, 0.45, 2.2);
        double actualFactor = newScale / ZoomTransform.ScaleX;

        // Keep point under mouse cursor stationary while zooming
        PanTransform.X = mousePos.X - (mousePos.X - PanTransform.X) * actualFactor;
        PanTransform.Y = mousePos.Y - (mousePos.Y - PanTransform.Y) * actualFactor;
        ZoomTransform.ScaleX = newScale;
        ZoomTransform.ScaleY = newScale;
        e.Handled = true;
    }

    // ==================== GRAPH RENDERING ====================

    public void RenderGraph()
    {
        if (GraphCanvas == null || ShowMissingCheckBox == null)
        {
            return;
        }

        GraphCanvas.Children.Clear();
        if (_skills.Count == 0)
        {
            return;
        }

        bool showMissing = ShowMissingCheckBox.IsChecked == true;
        var visibleByKey = _skills.ToDictionary(s => s.Key, StringComparer.Ordinal);
        var allByKey = _allSkills.ToDictionary(s => s.Key, StringComparer.Ordinal);

        // Collect installed skills that are NOT in the current filter (e.g. unlinked on selected agent)
        // but are referenced by a visible skill, so arrows never point into empty space.
        var unlinkedNeighbors = new List<SkillItemViewModel>();
        var unlinkedKeySet = new HashSet<string>(StringComparer.Ordinal);
        var missingNames = new List<string>();
        var missingSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var s in _skills)
        {
            foreach (var rel in s.Model.OutgoingRelations)
            {
                if (rel.IsMissing)
                {
                    if (showMissing && missingSet.Add(rel.TargetSkillName))
                    {
                        missingNames.Add(rel.TargetSkillName);
                    }
                }
                else if (rel.TargetSkillKey != null
                    && !visibleByKey.ContainsKey(rel.TargetSkillKey)
                    && allByKey.TryGetValue(rel.TargetSkillKey, out var unlinkedSkill)
                    && unlinkedKeySet.Add(rel.TargetSkillKey))
                {
                    unlinkedNeighbors.Add(unlinkedSkill);
                }
            }
        }

        double viewW = Math.Max(740, ViewportHost.ActualWidth > 0 ? ViewportHost.ActualWidth : ActualWidth - 28);
        double viewH = Math.Max(520, ViewportHost.ActualHeight > 0 ? ViewportHost.ActualHeight : ActualHeight - 64);
        double cx = viewW / 2.0;
        double cy = viewH / 2.0;

        // Compute default positions ONLY for nodes that don't have a saved/dragged position yet
        EnsureDefaultPositions(cx, cy, viewW, viewH, unlinkedNeighbors, missingNames);
        _hasInitializedLayout = true;

        // Determine selected neighborhood for highlight/dimming
        var highlightedKeys = new HashSet<string>(StringComparer.Ordinal);
        var highlightedMissing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (_selectedSkill != null && visibleByKey.ContainsKey(_selectedSkill.Key))
        {
            highlightedKeys.Add(_selectedSkill.Key);
            foreach (var r in _selectedSkill.Model.OutgoingRelations)
            {
                if (r.IsMissing) highlightedMissing.Add(r.TargetSkillName);
                else if (r.TargetSkillKey != null) highlightedKeys.Add(r.TargetSkillKey);
            }
            foreach (var r in _selectedSkill.Model.IncomingRelations)
            {
                highlightedKeys.Add(r.SourceSkillKey);
            }
        }

        bool hasSelection = highlightedKeys.Count > 0;
        var accentBrush = GetBrush("AccentPrimaryBrush", Colors.DodgerBlue);
        var mutedBrush = GetBrush("TextMutedBrush", Colors.Gray);
        var warningBrush = GetBrush("WarningBrush", Colors.Orange);

        // 1. Draw Edges (only to nodes that are actually rendered!)
        foreach (var source in _skills)
        {
            if (!_nodePositions.TryGetValue(source.Key, out var fromPt)) continue;

            foreach (var rel in source.Model.OutgoingRelations)
            {
                Point toPt;
                double targetW;
                double targetH;
                bool isDirectEdge;

                if (rel.IsMissing)
                {
                    var mId = MissingNodeId(rel.TargetSkillName);
                    if (!showMissing || !_nodePositions.TryGetValue(mId, out toPt)) continue;
                    targetW = MissingNodeW;
                    targetH = MissingNodeH;
                    isDirectEdge = _selectedSkill?.Key == source.Key;
                }
                else
                {
                    if (rel.TargetSkillKey == null) continue;
                    bool isRenderedTarget = visibleByKey.ContainsKey(rel.TargetSkillKey) || unlinkedKeySet.Contains(rel.TargetSkillKey);
                    if (!isRenderedTarget || !_nodePositions.TryGetValue(rel.TargetSkillKey, out toPt)) continue;

                    targetW = InstalledNodeW;
                    targetH = InstalledNodeH;
                    isDirectEdge = _selectedSkill != null &&
                        (_selectedSkill.Key == source.Key || _selectedSkill.Key == rel.TargetSkillKey);
                }

                var stroke = rel.IsMissing
                    ? warningBrush
                    : (rel.Kind == RelationKind.ExplicitDependency ? accentBrush : mutedBrush);
                double thickness = rel.Kind == RelationKind.ExplicitDependency ? 2.0 : 1.4;
                bool isDashed = rel.IsMissing || rel.Kind == RelationKind.BodyReference || (rel.TargetSkillKey != null && unlinkedKeySet.Contains(rel.TargetSkillKey));
                double opacity = !hasSelection ? 0.78 : (isDirectEdge ? 0.96 : 0.14);

                DrawCurvedArrow(fromPt, InstalledNodeW, InstalledNodeH, toPt, targetW, targetH, stroke, thickness, isDashed, opacity);
            }
        }

        // 2. Draw Installed Visible Skill Nodes (draggable)
        foreach (var skill in _skills)
        {
            if (!_nodePositions.TryGetValue(skill.Key, out var pt)) continue;
            bool isSelected = _selectedSkill?.Key == skill.Key;
            bool isNeighbor = !hasSelection || highlightedKeys.Contains(skill.Key);
            DrawInstalledNode(skill, pt, isSelected, isUnlinkedInFilter: false, isNeighbor ? 1.0 : 0.35);
        }

        // 3. Draw Referenced-but-Unlinked-in-Current-Filter Nodes (draggable & clickable to jump!)
        foreach (var skill in unlinkedNeighbors)
        {
            if (!_nodePositions.TryGetValue(skill.Key, out var pt)) continue;
            bool isNeighbor = !hasSelection || highlightedKeys.Contains(skill.Key);
            DrawInstalledNode(skill, pt, isSelected: false, isUnlinkedInFilter: true, isNeighbor ? 0.85 : 0.25);
        }

        // 4. Draw Missing Dependency Ghost Nodes (draggable)
        foreach (var name in missingNames)
        {
            var mId = MissingNodeId(name);
            if (!_nodePositions.TryGetValue(mId, out var pt)) continue;
            bool isNeighbor = !hasSelection || highlightedMissing.Contains(name);
            DrawMissingNode(name, mId, pt, isNeighbor ? 0.95 : 0.25);
        }
    }

    private void EnsureDefaultPositions(
        double cx, double cy, double viewW, double viewH,
        List<SkillItemViewModel> unlinkedNeighbors,
        List<string> missingNames)
    {
        var ordered = _skills
            .OrderByDescending(s => s.Model.OutgoingRelations.Count + s.Model.IncomingRelations.Count)
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (ordered.Count == 1)
        {
            _nodePositions.TryAdd(ordered[0].Key, new Point(cx, cy));
        }
        else if (ordered.Count <= 3)
        {
            double rx = Math.Min(viewW * 0.28, 220);
            double ry = Math.Min(viewH * 0.26, 150);
            for (int i = 0; i < ordered.Count; i++)
            {
                double angle = -Math.PI / 2 + (2 * Math.PI * i / ordered.Count);
                _nodePositions.TryAdd(ordered[i].Key, new Point(cx + rx * Math.Cos(angle), cy + ry * Math.Sin(angle)));
            }
        }
        else
        {
            var hub = ordered[0];
            bool useHubCenter = (hub.Model.OutgoingRelations.Count + hub.Model.IncomingRelations.Count) >= 2;
            int ringStart = useHubCenter ? 1 : 0;
            if (useHubCenter)
            {
                _nodePositions.TryAdd(hub.Key, new Point(cx, cy));
            }

            int ringCount = ordered.Count - ringStart;
            double rx = Math.Min(viewW * (missingNames.Count > 0 ? 0.30 : 0.35), 290);
            double ry = Math.Min(viewH * (missingNames.Count > 0 ? 0.30 : 0.35), 210);
            for (int i = 0; i < ringCount; i++)
            {
                double angle = -Math.PI / 2 + (2 * Math.PI * i / ringCount);
                _nodePositions.TryAdd(ordered[ringStart + i].Key, new Point(cx + rx * Math.Cos(angle), cy + ry * Math.Sin(angle)));
            }
        }

        // Place any unlinked installed neighbors on a clean mid-outer ring
        if (unlinkedNeighbors.Count > 0)
        {
            double urx = Math.Min(viewW * 0.36, 330);
            double ury = Math.Min(viewH * 0.36, 235);
            for (int i = 0; i < unlinkedNeighbors.Count; i++)
            {
                double angle = -Math.PI / 6 + (2 * Math.PI * i / unlinkedNeighbors.Count);
                _nodePositions.TryAdd(unlinkedNeighbors[i].Key, new Point(cx + urx * Math.Cos(angle), cy + ury * Math.Sin(angle)));
            }
        }

        if (missingNames.Count > 0)
        {
            double orx = Math.Min(viewW * 0.44, 410);
            double ory = Math.Min(viewH * 0.44, 290);
            for (int i = 0; i < missingNames.Count; i++)
            {
                double angle = -Math.PI / 3 + (2 * Math.PI * i / missingNames.Count);
                _nodePositions.TryAdd(MissingNodeId(missingNames[i]), new Point(cx + orx * Math.Cos(angle), cy + ory * Math.Sin(angle)));
            }
        }
    }

    private void DrawCurvedArrow(
        Point fromCenter, double fromW, double fromH,
        Point toCenter, double toW, double toH,
        Brush stroke, double thickness, bool dashed, double opacity)
    {
        var dx = toCenter.X - fromCenter.X;
        var dy = toCenter.Y - fromCenter.Y;
        var len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 20) return;

        // Curve control point offset perpendicular to the line
        var ux = dx / len;
        var uy = dy / len;
        double curveOffset = Math.Min(22, len * 0.08);
        var control = new Point(
            (fromCenter.X + toCenter.X) / 2.0 - uy * curveOffset,
            (fromCenter.Y + toCenter.Y) / 2.0 + ux * curveOffset);

        // Exact intersection with source & target rectangle borders (+4px margin so arrowhead is crisp & never clipped!)
        var start = IntersectRectBorder(fromCenter, control, fromW / 2.0 + 3, fromH / 2.0 + 3);
        var end = IntersectRectBorder(toCenter, control, toW / 2.0 + 4, toH / 2.0 + 4);

        var figure = new PathFigure { StartPoint = start };
        figure.Segments.Add(new QuadraticBezierSegment(control, end, isStroked: true));
        var geometry = new PathGeometry([figure]);

        var path = new Path
        {
            Data = geometry,
            Stroke = stroke,
            StrokeThickness = thickness,
            Opacity = opacity,
            IsHitTestVisible = false
        };
        if (dashed)
        {
            path.StrokeDashArray = [4, 3];
        }
        GraphCanvas.Children.Add(path);

        // Arrowhead aligned to curve tangent (control -> end)
        var tdx = end.X - control.X;
        var tdy = end.Y - control.Y;
        var tlen = Math.Sqrt(tdx * tdx + tdy * tdy);
        if (tlen < 1) return;
        var tux = tdx / tlen;
        var tuy = tdy / tlen;

        const double arrowSize = 8.5;
        var p1 = new Point(end.X - tux * arrowSize - tuy * (arrowSize * 0.52), end.Y - tuy * arrowSize + tux * (arrowSize * 0.52));
        var p2 = new Point(end.X - tux * arrowSize + tuy * (arrowSize * 0.52), end.Y - tuy * arrowSize - tux * (arrowSize * 0.52));

        var arrowHead = new Polygon
        {
            Points = [end, p1, p2],
            Fill = stroke,
            Opacity = opacity,
            IsHitTestVisible = false
        };
        GraphCanvas.Children.Add(arrowHead);
    }

    private static Point IntersectRectBorder(Point rectCenter, Point towards, double halfW, double halfH)
    {
        double dx = towards.X - rectCenter.X;
        double dy = towards.Y - rectCenter.Y;
        if (Math.Abs(dx) < 0.001 && Math.Abs(dy) < 0.001)
        {
            return rectCenter;
        }

        double tx = Math.Abs(dx) > 0.001 ? halfW / Math.Abs(dx) : double.PositiveInfinity;
        double ty = Math.Abs(dy) > 0.001 ? halfH / Math.Abs(dy) : double.PositiveInfinity;
        double t = Math.Min(tx, ty);
        return new Point(rectCenter.X + dx * t, rectCenter.Y + dy * t);
    }

    private void DrawInstalledNode(SkillItemViewModel skill, Point center, bool isSelected, bool isUnlinkedInFilter, double opacity)
    {
        var container = new Grid
        {
            Width = InstalledNodeW,
            Height = InstalledNodeH,
            Cursor = Cursors.Hand,
            Opacity = opacity,
            ToolTip = isUnlinkedInFilter
                ? $"{skill.Name}\n현재 필터(에이전트)에 미연결 상태 · 클릭하여 이동 및 연결"
                : $"{skill.Name}\n드래그하여 위치 이동 · 클릭하여 상세 보기"
        };

        if (isUnlinkedInFilter)
        {
            container.Children.Add(new Rectangle
            {
                RadiusX = 10,
                RadiusY = 10,
                Fill = GetBrush("BgSurfaceBrush", Colors.DarkSlateGray),
                Stroke = GetBrush("BorderStrongBrush", Colors.Gray),
                StrokeThickness = 1.2,
                StrokeDashArray = [4, 2]
            });
        }
        else
        {
            container.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = GetBrush(isSelected ? "BgSelectedBrush" : "BgElevatedBrush", Colors.DarkSlateGray),
                BorderBrush = GetBrush(isSelected ? "AccentPrimaryBrush" : "BorderStrongBrush", Colors.Gray),
                BorderThickness = new Thickness(isSelected ? 2 : 1)
            });
        }

        var stack = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 7, 10, 7)
        };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
        titleRow.Children.Add(new Ellipse
        {
            Width = 7,
            Height = 7,
            Margin = new Thickness(0, 0, 6, 0),
            Fill = GetBrush(isUnlinkedInFilter ? "TextMutedBrush" : (skill.IsActive ? "SuccessBrush" : "TextMutedBrush"), Colors.LimeGreen)
        });
        titleRow.Children.Add(new TextBlock
        {
            Text = skill.Name,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = GetBrush(isUnlinkedInFilter ? "TextSecondaryBrush" : "TextPrimaryBrush", Colors.White),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 116
        });
        stack.Children.Add(titleRow);

        var subText = isUnlinkedInFilter
            ? "현재 필터 미연결 (클릭 이동)"
            : (skill.HasMissingDependencies
                ? $"연관 {skill.InstalledRelationCount} · 누락 {skill.MissingDependencyCount}"
                : $"에이전트 {skill.ActiveAgentCount} · 연관 {skill.InstalledRelationCount}");

        stack.Children.Add(new TextBlock
        {
            Text = subText,
            FontSize = 10.5,
            Foreground = GetBrush(!isUnlinkedInFilter && skill.HasMissingDependencies ? "WarningBrush" : "TextMutedBrush", Colors.LightGray),
            Margin = new Thickness(0, 3, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        container.Children.Add(stack);
        AttachNodeDragHandlers(container, skill.Key, skill);

        Canvas.SetLeft(container, center.X - InstalledNodeW / 2.0);
        Canvas.SetTop(container, center.Y - InstalledNodeH / 2.0);
        GraphCanvas.Children.Add(container);
    }

    private void DrawMissingNode(string name, string nodeId, Point center, double opacity)
    {
        var container = new Grid
        {
            Width = MissingNodeW,
            Height = MissingNodeH,
            Cursor = Cursors.Hand,
            Opacity = opacity,
            ToolTip = $"미설치 의존 스킬: {name}\n드래그하여 위치 이동 가능"
        };

        container.Children.Add(new Rectangle
        {
            RadiusX = 9,
            RadiusY = 9,
            Fill = GetBrush("WarningSoftBrush", Color.FromArgb(40, 255, 180, 0)),
            Stroke = GetBrush("WarningBrush", Colors.Orange),
            StrokeThickness = 1.2,
            StrokeDashArray = [4, 2]
        });

        var stack = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(8, 0, 8, 0)
        };
        stack.Children.Add(new TextBlock
        {
            Text = name,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = GetBrush("WarningBrush", Colors.Orange),
            TextTrimming = TextTrimming.CharacterEllipsis,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        stack.Children.Add(new TextBlock
        {
            Text = "미설치 의존",
            FontSize = 10,
            Foreground = GetBrush("TextMutedBrush", Colors.Gray),
            HorizontalAlignment = HorizontalAlignment.Center
        });

        container.Children.Add(stack);
        AttachNodeDragHandlers(container, nodeId, null);

        Canvas.SetLeft(container, center.X - MissingNodeW / 2.0);
        Canvas.SetTop(container, center.Y - MissingNodeH / 2.0);
        GraphCanvas.Children.Add(container);
    }

    private void AttachNodeDragHandlers(UIElement element, string nodeId, SkillItemViewModel? skill)
    {
        element.MouseLeftButtonDown += (s, e) =>
        {
            _draggingNodeId = nodeId;
            _draggingSkill = skill;
            _dragStartViewportPos = e.GetPosition(ViewportHost);
            _dragNodeOrigin = _nodePositions[nodeId];
            _didDragMove = false;
            ViewportHost.CaptureMouse();
            e.Handled = true;
        };
    }

    private static string MissingNodeId(string name) => "missing:" + name.ToLowerInvariant();

    private Brush GetBrush(string key, Color fallback)
        => TryFindResource(key) as Brush ?? new SolidColorBrush(fallback);
}
