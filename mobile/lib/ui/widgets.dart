import 'package:flutter/material.dart';
import 'package:provider/provider.dart';

import '../state/session.dart';
import 'palettes.dart';

export 'palettes.dart';

/// App theme in the chosen [palette]. [highContrast] uses near-black/white surfaces, strong text and borders (WCAG AAA
/// contrast for body text); [largeTargets] makes buttons, chips and fields bigger and easier to tap.
ThemeData lumaTheme(Brightness brightness, {bool highContrast = false, bool largeTargets = false, LumaPalette palette = LumaPalette.green}) {
  final dark = brightness == Brightness.dark;
  var scheme = ColorScheme.fromSeed(seedColor: palette.seed, brightness: brightness, surface: dark ? palette.darkSurface : palette.lightSurface);
  if (highContrast) {
    scheme = scheme.copyWith(
      surface: dark ? Colors.black : Colors.white,
      onSurface: dark ? Colors.white : Colors.black,
      onSurfaceVariant: dark ? const Color(0xFFE6E6E6) : const Color(0xFF1F1F1F),
      primary: dark ? palette.hcDarkPrimary : palette.hcLightPrimary,
      onPrimary: dark ? Colors.black : Colors.white,
      primaryContainer: dark ? palette.hcDarkContainer : palette.hcLightContainer,
      onPrimaryContainer: dark ? Colors.white : Colors.black,
      secondaryContainer: dark ? (palette.hcDarkSecondary ?? palette.hcDarkContainer) : (palette.hcLightSecondary ?? palette.hcLightContainer),
      onSecondaryContainer: dark ? Colors.white : Colors.black,
      outline: dark ? Colors.white : Colors.black,
      outlineVariant: dark ? const Color(0xFFBDBDBD) : const Color(0xFF424242),
      error: dark ? const Color(0xFFFFB4AB) : const Color(0xFF8C0009),
    );
  }

  final buttonHeight = largeTargets ? 60.0 : 50.0;
  final borderWidth = highContrast ? 2.0 : 1.0;
  return ThemeData(
    colorScheme: scheme,
    scaffoldBackgroundColor: scheme.surface,
    materialTapTargetSize: MaterialTapTargetSize.padded,
    visualDensity: largeTargets ? const VisualDensity(horizontal: 2, vertical: 2) : VisualDensity.standard,
    cardTheme: CardThemeData(
      elevation: 0,
      color: highContrast ? scheme.surface : (dark ? palette.darkCard : Colors.white),
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.circular(18),
        side: BorderSide(color: highContrast ? scheme.outline : scheme.outlineVariant.withValues(alpha: 0.5), width: borderWidth),
      ),
      margin: EdgeInsets.zero,
    ),
    inputDecorationTheme: InputDecorationTheme(
      border: OutlineInputBorder(
        borderRadius: BorderRadius.circular(12),
        borderSide: BorderSide(width: borderWidth),
      ),
      enabledBorder: highContrast
          ? OutlineInputBorder(
              borderRadius: BorderRadius.circular(12),
              borderSide: BorderSide(color: scheme.outline, width: 2),
            )
          : null,
      isDense: !largeTargets,
      contentPadding: largeTargets ? const EdgeInsets.symmetric(horizontal: 16, vertical: 18) : null,
    ),
    filledButtonTheme: FilledButtonThemeData(
      style: FilledButton.styleFrom(
        minimumSize: Size.fromHeight(buttonHeight),
        shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(14)),
        textStyle: TextStyle(fontSize: largeTargets ? 18 : null, fontWeight: highContrast ? FontWeight.w700 : null),
      ),
    ),
    outlinedButtonTheme: OutlinedButtonThemeData(
      style: OutlinedButton.styleFrom(
        minimumSize: Size(64, largeTargets ? 56 : 44),
        side: BorderSide(color: highContrast ? scheme.outline : scheme.outlineVariant, width: borderWidth),
      ),
    ),
    textButtonTheme: TextButtonThemeData(style: TextButton.styleFrom(minimumSize: Size(48, largeTargets ? 56 : 44))),
    chipTheme: ChipThemeData(
      padding: largeTargets ? const EdgeInsets.symmetric(horizontal: 12, vertical: 10) : null,
      // A theme labelStyle replaces Flutter's default entirely, so it must carry size, weight and a colour; the chip
      // only resolves a state-dependent *colour*, so selection is handled with WidgetStateColor.
      labelStyle: TextStyle(
        fontSize: largeTargets ? 17 : 14,
        fontWeight: FontWeight.w500,
        color: WidgetStateColor.resolveWith((states) => states.contains(WidgetState.selected) ? scheme.onSecondaryContainer : scheme.onSurfaceVariant),
      ),
      side: highContrast ? BorderSide(color: scheme.outline, width: 1.5) : null,
    ),
    checkboxTheme: largeTargets ? const CheckboxThemeData(visualDensity: VisualDensity(horizontal: 2, vertical: 2)) : null,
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
    // Accent badges ("estimated portion") use the palette's tertiary colour, which keeps readable contrast on cards.
    final color = accent ? Theme.of(context).colorScheme.tertiary : Theme.of(context).colorScheme.primary;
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
  Widget build(BuildContext context) => MergeSemantics(
    child: Semantics(
      container: true,
      // Read as one sentence, e.g. "Protein: 23 of 67 grams".
      label: context.watch<Session>().t(target == null ? 'a11yAmount' : 'a11yProgress', {
        'label': label,
        'value': consumed.round(),
        'target': target ?? 0,
        'unit': unit == 'g' ? context.watch<Session>().t('a11yGrams') : unit,
      }),
      excludeSemantics: true,
      child: _bar(),
    ),
  );

  Widget _bar() => Column(
    crossAxisAlignment: CrossAxisAlignment.stretch,
    children: [
      Row(
        children: [
          Expanded(child: Label(label)),
          Flexible(child: Muted('${consumed.round()}${target != null ? ' / $target' : ''} $unit')),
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

double? parseNum(String s) => double.tryParse(s.trim().replaceAll(',', '.').replaceAll('½', '.5').replaceAll(RegExp(r'^\.'), '0.'));

/// Amounts of spoons, ladles and units: 0.5 → "½", 1.5 → "1½", 2 → "2", 1.25 → "1.25".
String fmtAmount(double v) {
  final whole = v.truncate();
  final rest = v - whole;
  if (rest.abs() < 1e-9) return '$whole';
  if ((rest - 0.5).abs() < 1e-9) return whole == 0 ? '½' : '$whole½';
  return v.toStringAsFixed(2).replaceAll(RegExp(r'0+$'), '');
}

/// A number box with large − and + buttons, so nobody has to type "0.5". [step] is 0.5 for spoons and units, 10 for grams.
class AmountStepper extends StatelessWidget {
  const AmountStepper({super.key, required this.controller, required this.step, required this.onChanged, this.label, this.suffix});
  final TextEditingController controller;
  final double step;
  final ValueChanged<double> onChanged;
  final String? label, suffix;

  void _bump(int direction) {
    final current = parseNum(controller.text) ?? 0;
    final next = ((current / step).round() + direction) * step;
    if (next < step) return; // never zero or less
    controller.text = fmtAmount(next);
    onChanged(next);
  }

  @override
  Widget build(BuildContext context) {
    final t = context.watch<Session>();
    return Row(
      children: [
        IconButton.filledTonal(tooltip: t.t('amountLess'), icon: const Icon(Icons.remove), onPressed: () => _bump(-1)),
        const SizedBox(width: 8),
        Expanded(
          child: TextField(
            controller: controller,
            textAlign: TextAlign.center,
            keyboardType: const TextInputType.numberWithOptions(decimal: true),
            decoration: InputDecoration(labelText: label, suffixText: suffix),
            onChanged: (v) {
              if (parseNum(v) case final n?) onChanged(n);
            },
          ),
        ),
        const SizedBox(width: 8),
        IconButton.filledTonal(tooltip: t.t('amountMore'), icon: const Icon(Icons.add), onPressed: () => _bump(1)),
      ],
    );
  }
}

/// Text size, high contrast and bigger buttons. Used in Settings and (text size only) on the first screen.
class DisplayControls extends StatelessWidget {
  const DisplayControls({super.key, this.compact = false});
  final bool compact;

  @override
  Widget build(BuildContext context) {
    final s = context.watch<Session>();
    final sizes = <double, String>{1.0: s.t('textNormal'), 1.3: s.t('textLarge'), 1.6: s.t('textExtraLarge')};
    final textSize = Semantics(
      container: true,
      label: s.t('textSize'),
      child: Choice<double>(
        label: compact ? null : s.t('textSize'),
        options: sizes,
        value: sizes.containsKey(s.textScale) ? s.textScale : 1.0,
        onChanged: s.setTextScale,
      ),
    );
    if (compact) {
      return Row(
        children: [
          const ExcludeSemantics(
            child: Text('Aa', style: TextStyle(fontWeight: FontWeight.w700)),
          ),
          const SizedBox(width: 12),
          Expanded(child: textSize),
        ],
      );
    }
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        textSize,
        const SizedBox(height: 16),
        const PaletteChoice(),
        const SizedBox(height: 8),
        SwitchListTile(
          contentPadding: EdgeInsets.zero,
          title: Text(s.t('highContrast')),
          subtitle: Text(s.t('highContrastHelp')),
          value: s.highContrast,
          onChanged: s.setHighContrast,
        ),
        SwitchListTile(
          contentPadding: EdgeInsets.zero,
          title: Text(s.t('largeButtons')),
          subtitle: Text(s.t('largeButtonsHelp')),
          value: s.largeTargets,
          onChanged: s.setLargeTargets,
        ),
        Muted(s.t('displayHint')),
      ],
    );
  }
}

/// The app's colours, each shown with a colour dot. Stored on the device.
class PaletteChoice extends StatelessWidget {
  const PaletteChoice({super.key});

  @override
  Widget build(BuildContext context) {
    final s = context.watch<Session>();
    return Semantics(
      container: true,
      label: s.t('colours'),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Padding(padding: const EdgeInsets.only(bottom: 6), child: Label(s.t('colours'))),
          Wrap(
            spacing: 8,
            runSpacing: 8,
            children: [
              for (final p in LumaPalette.values)
                ChoiceChip(
                  avatar: ExcludeSemantics(child: CircleAvatar(backgroundColor: p.seed)),
                  label: Text(s.t('palette_${p.name}')),
                  selected: s.palette == p,
                  onSelected: (_) => s.setPalette(p),
                ),
            ],
          ),
        ],
      ),
    );
  }
}
