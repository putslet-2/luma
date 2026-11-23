import 'dart:math' as math;

import 'package:flutter/material.dart';

import '../api/reports.dart';

/// A small line chart drawn with CustomPaint (no chart package). [points] are shown as dots; [line] (e.g. weekly
/// averages) as a line over them. Screen readers hear [summary] instead of the drawing. [from]/[to] fix the time axis
/// to a chosen period (e.g. "90 days"); without them the axis spans the data, so one weigh-in a day after a weekly
/// average point would be drawn at the opposite edge as if 90 days apart.
class LineChart extends StatelessWidget {
  const LineChart({super.key, required this.points, this.line = const [], required this.summary, this.format, this.height = 160, this.from, this.to});
  final List<Point> points;
  final List<Point> line;
  final DateTime? from, to;
  final String summary;
  final String Function(double)? format;
  final double height;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final scheme = theme.colorScheme;
    final label = theme.textTheme.labelSmall!.copyWith(color: scheme.onSurfaceVariant);
    return Semantics(
      label: summary,
      excludeSemantics: true,
      child: SizedBox(
        height: height,
        width: double.infinity,
        child: CustomPaint(
          painter: _LinePainter(
            points: points,
            line: line,
            dot: scheme.primary.withValues(alpha: line.isEmpty ? 1 : 0.45),
            stroke: scheme.primary,
            grid: scheme.outlineVariant,
            label: label,
            format: format ?? (v) => v.toStringAsFixed(1),
            textScaler: MediaQuery.textScalerOf(context),
            from: from,
            to: to,
          ),
        ),
      ),
    );
  }
}

class _LinePainter extends CustomPainter {
  _LinePainter({
    required this.points,
    required this.line,
    required this.dot,
    required this.stroke,
    required this.grid,
    required this.label,
    required this.format,
    required this.textScaler,
    this.from,
    this.to,
  });
  final List<Point> points, line;
  final DateTime? from, to;
  final Color dot, stroke, grid;
  final TextStyle label;
  final String Function(double) format;
  final TextScaler textScaler;

  @override
  void paint(Canvas canvas, Size size) {
    final all = [...points, ...line];
    if (all.isEmpty) return;
    var lo = all.map((p) => p.value).reduce(math.min);
    var hi = all.map((p) => p.value).reduce(math.max);
    if (hi - lo < 1) {
      final mid = (hi + lo) / 2;
      lo = mid - 0.5;
      hi = mid + 0.5;
    }
    final pad = (hi - lo) * 0.1;
    lo -= pad;
    hi += pad;
    var t0 = all.map((p) => p.date).reduce((a, b) => a.isBefore(b) ? a : b);
    var t1 = all.map((p) => p.date).reduce((a, b) => a.isAfter(b) ? a : b);
    final fixedAxis = from != null && to != null;
    if (fixedAxis) {
      if (from!.isBefore(t0)) t0 = from!;
      if (to!.isAfter(t1)) t1 = to!;
    }
    final span = math.max(1, t1.difference(t0).inDays);

    TextPainter text(String s) => TextPainter(text: TextSpan(text: s, style: label), textDirection: TextDirection.ltr, textScaler: textScaler)..layout();
    final top = text(format(hi - pad));
    final bottom = text(format(lo + pad));
    final left = math.max(top.width, bottom.width) + 6;
    final chart = Rect.fromLTWH(left, 4, math.max(1, size.width - left - 6), math.max(1, size.height - 8));

    final gridPaint = Paint()
      ..color = grid
      ..strokeWidth = 1;
    canvas.drawLine(chart.topLeft, chart.topRight, gridPaint);
    canvas.drawLine(chart.bottomLeft, chart.bottomRight, gridPaint);
    top.paint(canvas, Offset(0, chart.top));
    bottom.paint(canvas, Offset(0, chart.bottom - bottom.height));

    Offset at(Point p) => Offset(
      chart.left + (all.length == 1 && !fixedAxis ? chart.width / 2 : chart.width * p.date.difference(t0).inDays / span),
      chart.bottom - chart.height * (p.value - lo) / (hi - lo),
    );

    final dotPaint = Paint()..color = dot;
    for (final p in points) {
      canvas.drawCircle(at(p), 3.5, dotPaint);
    }
    if (line.length >= 2) {
      final path = Path()..moveTo(at(line.first).dx, at(line.first).dy);
      for (final p in line.skip(1)) {
        path.lineTo(at(p).dx, at(p).dy);
      }
      canvas.drawPath(
        path,
        Paint()
          ..color = stroke
          ..strokeWidth = 2.5
          ..style = PaintingStyle.stroke
          ..strokeCap = StrokeCap.round
          ..strokeJoin = StrokeJoin.round,
      );
    } else if (line.length == 1) {
      canvas.drawCircle(at(line.first), 4.5, Paint()..color = stroke);
    }
  }

  @override
  bool shouldRepaint(_LinePainter old) =>
      old.points != points || old.line != line || old.dot != dot || old.label != label || old.from != from || old.to != to;
}

/// One bar per day (e.g. calories), with an optional target line. Days without a value show no bar, never a zero.
class DayBars extends StatelessWidget {
  const DayBars({super.key, required this.values, required this.labels, this.target, required this.summary, this.height = 120});
  final List<int?> values;
  final List<String> labels;
  final int? target;
  final String summary;
  final double height;

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    final max = [...values.whereType<int>(), ?target, 1].reduce(math.max).toDouble();
    return Semantics(
      label: summary,
      excludeSemantics: true,
      child: SizedBox(
        height: height,
        child: Row(
          crossAxisAlignment: CrossAxisAlignment.end,
          children: [
            for (var i = 0; i < values.length; i++)
              Expanded(
                child: Column(
                  mainAxisAlignment: MainAxisAlignment.end,
                  children: [
                    Expanded(
                      child: LayoutBuilder(
                        builder: (context, c) => Stack(
                          alignment: Alignment.bottomCenter,
                          children: [
                            if (target != null)
                              Positioned(
                                bottom: c.maxHeight * target! / max,
                                left: 0,
                                right: 0,
                                child: Container(height: 1, color: scheme.outline),
                              ),
                            if (values[i] case final v?)
                              Container(
                                width: 18,
                                height: math.max(2, c.maxHeight * v / max),
                                decoration: BoxDecoration(color: scheme.primary, borderRadius: const BorderRadius.vertical(top: Radius.circular(4))),
                              ),
                          ],
                        ),
                      ),
                    ),
                    const SizedBox(height: 4),
                    Text(labels[i], style: Theme.of(context).textTheme.labelSmall, maxLines: 1, overflow: TextOverflow.clip),
                  ],
                ),
              ),
          ],
        ),
      ),
    );
  }
}
