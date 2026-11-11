import 'package:flutter/material.dart';

ThemeData lumaTheme(Brightness brightness) {
  final dark = brightness == Brightness.dark;
  final scheme = ColorScheme.fromSeed(
    seedColor: const Color(0xFF2F7D6D),
    brightness: brightness,
    surface: dark ? const Color(0xFF121715) : const Color(0xFFFAF7F2),
  );
  return ThemeData(
    colorScheme: scheme,
    scaffoldBackgroundColor: scheme.surface,
    cardTheme: CardThemeData(
      elevation: 0,
      color: dark ? const Color(0xFF1B2220) : Colors.white,
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.circular(18),
        side: BorderSide(color: scheme.outlineVariant.withValues(alpha: 0.5)),
      ),
      margin: EdgeInsets.zero,
    ),
    inputDecorationTheme: InputDecorationTheme(border: OutlineInputBorder(borderRadius: BorderRadius.circular(12)), isDense: true),
    filledButtonTheme: FilledButtonThemeData(
      style: FilledButton.styleFrom(
        minimumSize: const Size.fromHeight(50),
        shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(14)),
      ),
    ),
  );
}

/// Centred, width-limited scrolling page with consistent padding.
class AppPage extends StatelessWidget {
  const AppPage({super.key, required this.children, this.title});
  final List<Widget> children;
  final String? title;

  @override
  Widget build(BuildContext context) => SafeArea(
    child: ListView(
      padding: const EdgeInsets.all(16),
      children: [
        Center(
          child: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 640),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                if (title != null)
                  Padding(
                    padding: const EdgeInsets.only(bottom: 16),
                    child: Text(title!, style: Theme.of(context).textTheme.headlineMedium?.copyWith(fontWeight: FontWeight.w700)),
                  ),
                ...gap(children),
              ],
            ),
          ),
        ),
      ],
    ),
  );
}

List<Widget> gap(List<Widget> children, [double size = 16]) => [
  for (var i = 0; i < children.length; i++) ...[if (i > 0) SizedBox(height: size), children[i]],
];

class Section extends StatelessWidget {
  const Section({super.key, required this.children, this.soft = false});
  final List<Widget> children;
  final bool soft;

  @override
  Widget build(BuildContext context) => Card(
    color: soft ? Theme.of(context).colorScheme.primaryContainer.withValues(alpha: 0.35) : null,
    child: Padding(
      padding: const EdgeInsets.all(16),
      child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: gap(children, 12)),
    ),
  );
}

class Label extends StatelessWidget {
  const Label(this.text, {super.key});
  final String text;
  @override
  Widget build(BuildContext context) => Text(
    text.toUpperCase(),
    style: Theme.of(context).textTheme.labelMedium
        ?.copyWith(fontWeight: FontWeight.w600, letterSpacing: 0.4, color: Theme.of(context).colorScheme.onSurfaceVariant),
  );
}

class Muted extends StatelessWidget {
  const Muted(this.text, {super.key, this.color});
  final String text;
  final Color? color;
  @override
  Widget build(BuildContext context) =>
      Text(text, style: Theme.of(context).textTheme.bodySmall?.copyWith(color: color ?? Theme.of(context).colorScheme.onSurfaceVariant));
}

class Badge2 extends StatelessWidget {
  const Badge2(this.text, {super.key, this.accent = false});
  final String text;
  final bool accent;
  @override
  Widget build(BuildContext context) {
    final color = accent ? const Color(0xFFC9803D) : Theme.of(context).colorScheme.primary;
    return Align(
      alignment: Alignment.centerLeft,
      child: Container(
        padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 2),
        decoration: BoxDecoration(
          border: Border.all(color: color),
          borderRadius: BorderRadius.circular(99),
        ),
        child: Text(
          text,
          style: TextStyle(color: color, fontSize: 12, fontWeight: FontWeight.w600),
        ),
      ),
    );
  }
}

/// Neutral progress: no red "over" state. The label carries the numbers.
class NutrientBar extends StatelessWidget {
  const NutrientBar({super.key, required this.label, required this.consumed, required this.target, this.unit = 'g'});
  final String label;
  final double consumed;
  final int? target;
  final String unit;

  @override
  Widget build(BuildContext context) => Column(
    crossAxisAlignment: CrossAxisAlignment.stretch,
    children: [
      Row(
        children: [
          Expanded(child: Label(label)),
          Muted('${consumed.round()}${target != null ? ' / $target' : ''} $unit'),
        ],
      ),
      const SizedBox(height: 6),
      ClipRRect(
        borderRadius: BorderRadius.circular(5),
        child: LinearProgressIndicator(value: target == null || target == 0 ? 0 : (consumed / target!).clamp(0, 1).toDouble(), minHeight: 10),
      ),
    ],
  );
}

/// Single-select chips.
class Choice<T> extends StatelessWidget {
  const Choice({super.key, required this.options, required this.value, required this.onChanged, this.label, this.help});
  final Map<T, String> options;
  final T? value;
  final ValueChanged<T> onChanged;
  final String? label, help;

  @override
  Widget build(BuildContext context) => Column(
    crossAxisAlignment: CrossAxisAlignment.start,
    children: [
      if (label != null) Padding(padding: const EdgeInsets.only(bottom: 6), child: Label(label!)),
      if (help != null) Padding(padding: const EdgeInsets.only(bottom: 8), child: Muted(help!)),
      Wrap(
        spacing: 8,
        runSpacing: 8,
        children: [for (final e in options.entries) ChoiceChip(label: Text(e.value), selected: e.key == value, onSelected: (_) => onChanged(e.key))],
      ),
    ],
  );
}

class ErrorLine extends StatelessWidget {
  const ErrorLine(this.text, {super.key});
  final String? text;
  @override
  Widget build(BuildContext context) =>
      text == null || text!.isEmpty ? const SizedBox.shrink() : Text(text!, style: TextStyle(color: Theme.of(context).colorScheme.error));
}

String fmtNum(double v, [int digits = 0]) => v.toStringAsFixed(digits);

double? parseNum(String s) => double.tryParse(s.trim().replaceAll(',', '.'));
