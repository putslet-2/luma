import 'package:flutter/material.dart';

/// Simple drawn hand shapes for the portion guide: the part of the hand that measures is filled, the rest is outlined.
/// Decorative only; the guide's text says the same thing, so screen readers skip the drawing.
class HandDrawing extends StatelessWidget {
  const HandDrawing(this.kind, {super.key, this.size = 72});

  /// palm, fist, cupped-hand or thumb.
  final String kind;
  final double size;

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    return ExcludeSemantics(
      child: SizedBox.square(
        dimension: size,
        child: CustomPaint(painter: _HandPainter(kind, fill: scheme.primary, line: scheme.onSurfaceVariant)),
      ),
    );
  }
}

class _HandPainter extends CustomPainter {
  _HandPainter(this.kind, {required this.fill, required this.line});
  final String kind;
  final Color fill, line;

  @override
  void paint(Canvas canvas, Size size) {
    final s = size.width / 100; // draw on a 100 × 100 grid
    canvas.scale(s);
    final filled = Paint()..color = fill.withValues(alpha: 0.85);
    final soft = Paint()..color = fill.withValues(alpha: 0.18);
    final outline = Paint()
      ..color = line.withValues(alpha: 0.7)
      ..style = PaintingStyle.stroke
      ..strokeWidth = 2.5
      ..strokeJoin = StrokeJoin.round;

    RRect r(double l, double t, double w, double h, double radius) => RRect.fromLTRBR(l, t, l + w, t + h, Radius.circular(radius));
    void both(RRect rr, Paint p) {
      canvas.drawRRect(rr, p);
      canvas.drawRRect(rr, outline);
    }

    switch (kind) {
      case 'palm':
        // Four fingers (outlined only) above a filled palm, thumb to the side.
        for (var i = 0; i < 4; i++) {
          both(r(28 + i * 12.5, 8 + (i == 0 || i == 3 ? 8 : 0), 10, 36 - (i == 0 || i == 3 ? 8 : 0), 5), soft);
        }
        both(r(18, 26, 13, 30, 6.5), soft); // thumb
        both(r(26, 44, 52, 46, 12), filled); // palm
      case 'fist':
        both(r(20, 30, 62, 52, 16), filled);
        for (var i = 0; i < 4; i++) {
          canvas.drawArc(Rect.fromLTWH(24 + i * 14, 24, 14, 14), 3.14, 3.14, false, outline); // knuckles
        }
        both(r(16, 56, 48, 14, 7), soft); // thumb across the front
      case 'cupped-hand':
        // A bowl shape: the hollow of the hand, filled.
        final bowl = Path()
          ..moveTo(10, 40)
          ..quadraticBezierTo(50, 104, 90, 40)
          ..lineTo(80, 40)
          ..quadraticBezierTo(50, 82, 20, 40)
          ..close();
        final hollow = Path()
          ..moveTo(20, 40)
          ..quadraticBezierTo(50, 82, 80, 40)
          ..close();
        canvas.drawPath(hollow, filled);
        canvas.drawPath(hollow, outline);
        canvas.drawPath(bowl, soft);
        canvas.drawPath(bowl, outline);
      case 'thumb':
        both(r(30, 50, 46, 40, 12), soft); // the rest of the fist
        both(r(36, 10, 18, 56, 9), filled); // the whole thumb
        canvas.drawRRect(r(39.5, 14, 11, 12, 5), outline); // nail
    }
  }

  @override
  bool shouldRepaint(_HandPainter old) => old.kind != kind || old.fill != fill || old.line != line;
}
