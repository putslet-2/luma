import 'package:flutter/material.dart';
import 'package:provider/provider.dart';

import '../state/session.dart';
import 'palettes.dart';
import 'tokens.dart';

export 'palettes.dart';
export 'tokens.dart';

/// App theme in the chosen [palette]. [highContrast] uses near-black/white surfaces, strong text and borders (WCAG AAA
/// contrast for body text); [largeTargets] makes buttons, chips and fields bigger and easier to tap.
ThemeData lumaTheme(Brightness brightness, {bool highContrast = false, bool largeTargets = false, LumaPalette palette = LumaPalette.sage}) {
  final dark = brightness == Brightness.dark;
  var scheme = ColorScheme.fromSeed(seedColor: palette.seed, brightness: brightness, surface: dark ? palette.darkSurface : palette.lightSurface);
  if (palette.brand) {
    scheme = dark
        ? scheme.copyWith(
            primary: LumaColors.sageLight,
            onPrimary: const Color(0xFF10291D),
            primaryContainer: LumaColors.sageDeep,
            onPrimaryContainer: const Color(0xFFDDEEDD),
            secondaryContainer: LumaColors.sageDeepSelected,
            onSecondaryContainer: const Color(0xFFE3F1E4),
            tertiary: LumaColors.goldLight,
            tertiaryContainer: LumaColors.goldDeep,
            onTertiaryContainer: const Color(0xFFF6E7BB),
            onSurface: const Color(0xFFE7EDE8),
            onSurfaceVariant: const Color(0xFFB9C6BD),
            outlineVariant: LumaColors.nightLine,
            surfaceContainerHighest: const Color(0xFF26302A),
          )
        : scheme.copyWith(
            primary: LumaColors.forest,
            onPrimary: Colors.white,
            primaryContainer: LumaColors.sage,
            onPrimaryContainer: LumaColors.forestInk,
            secondaryContainer: LumaColors.sageSelected,
            onSecondaryContainer: LumaColors.forestInk,
            tertiary: LumaColors.gold,
            tertiaryContainer: LumaColors.goldSoft,
            onTertiaryContainer: LumaColors.goldInk,
            onSurface: LumaColors.ink,
            onSurfaceVariant: LumaColors.inkSoft,
            outlineVariant: LumaColors.beige,
            surfaceContainerHighest: LumaColors.beigeSoft,
          );
  }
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
    // Merged onto Material's defaults: a little more line spacing for body text and firmer titles, for easier reading.
    textTheme: const TextTheme(
      headlineMedium: TextStyle(fontWeight: FontWeight.w700, letterSpacing: -0.3),
      headlineSmall: TextStyle(fontWeight: FontWeight.w700, letterSpacing: -0.2),
      titleLarge: TextStyle(fontWeight: FontWeight.w600),
      titleMedium: TextStyle(fontWeight: FontWeight.w600),
      bodyLarge: TextStyle(height: 1.45),
      bodyMedium: TextStyle(height: 1.45),
    ),
    scaffoldBackgroundColor: scheme.surface,
    materialTapTargetSize: MaterialTapTargetSize.padded,
    visualDensity: largeTargets ? const VisualDensity(horizontal: 2, vertical: 2) : VisualDensity.standard,
    cardTheme: CardThemeData(
      elevation: 0,
      color: highContrast ? scheme.surface : (dark ? palette.darkCard : palette.lightCard),
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.circular(LumaRadius.l),
        side: BorderSide(color: highContrast ? scheme.outline : scheme.outlineVariant.withValues(alpha: 0.5), width: borderWidth),
      ),
      margin: EdgeInsets.zero,
    ),
    inputDecorationTheme: InputDecorationTheme(
      border: OutlineInputBorder(
        borderRadius: BorderRadius.circular(LumaRadius.m),
        borderSide: BorderSide(width: borderWidth),
      ),
      enabledBorder: highContrast
          ? OutlineInputBorder(
              borderRadius: BorderRadius.circular(LumaRadius.m),
              borderSide: BorderSide(color: scheme.outline, width: 2),
            )
          : null,
      isDense: !largeTargets,
      contentPadding: largeTargets ? const EdgeInsets.symmetric(horizontal: 16, vertical: 18) : null,
    ),
    filledButtonTheme: FilledButtonThemeData(
      style: FilledButton.styleFrom(
        minimumSize: Size.fromHeight(buttonHeight),
        shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(LumaRadius.button)),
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

/// A chip label that wraps instead of fading out. Chips default to one faded line, which cuts long labels
/// ("Beginner: explain things simply", "45 min of activity") at large text sizes.
class ChipText extends StatelessWidget {
  const ChipText(this.text, {super.key});
  final String text;
  @override
  Widget build(BuildContext context) => Text(text, maxLines: 4, softWrap: true, overflow: TextOverflow.visible);
}

/// Single choice. Short options ("Metric", "Vegan") are chips; when any option is a phrase ("Beginner: explain things
/// simply") they become full-width rows with a check mark, which read like a list, are easy to tap, and grow with the
/// text. (Material chips measure a wrapped label at the wrong width and let its last line spill out at large text.)
class Choice<T> extends StatelessWidget {
  const Choice({super.key, required this.options, required this.value, required this.onChanged, this.label, this.help});
  final Map<T, String> options;
  final T? value;
  final ValueChanged<T> onChanged;
  final String? label, help;

  /// Options longer than this are shown as rows.
  static const rowsAbove = 18;

  @override
  Widget build(BuildContext context) {
    final rows = options.values.any((v) => v.length > rowsAbove);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        if (label != null) Padding(padding: const EdgeInsets.only(bottom: 6), child: Label(label!)),
        if (help != null) Padding(padding: const EdgeInsets.only(bottom: 8), child: Muted(help!)),
        if (rows)
          for (final e in options.entries)
            Padding(
              padding: const EdgeInsets.only(bottom: 8),
              child: OptionRow(text: e.value, selected: e.key == value, onTap: () => onChanged(e.key)),
            )
        else
          Wrap(
            spacing: 8,
            runSpacing: 8,
            children: [
              for (final e in options.entries)
                ChoiceChip(label: ChipText(e.value), selected: e.key == value, onSelected: (_) => onChanged(e.key)),
            ],
          ),
      ],
    );
  }
}

/// One option in a single-choice list: a full-width row with a round check, at least 48 dp tall. Screen readers hear
/// it as a selectable button in a group, with its selected state.
class OptionRow extends StatelessWidget {
  const OptionRow({super.key, required this.text, required this.selected, required this.onTap});
  final String text;
  final bool selected;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    final chips = Theme.of(context).chipTheme;
    final radius = BorderRadius.circular(LumaRadius.m);
    return Semantics(
      button: true,
      selected: selected,
      inMutuallyExclusiveGroup: true,
      excludeSemantics: true,
      label: text,
      child: Material(
        color: selected ? scheme.secondaryContainer : Colors.transparent,
        shape: RoundedRectangleBorder(
          borderRadius: radius,
          side: BorderSide(color: selected ? scheme.primary : (chips.side?.color ?? scheme.outlineVariant), width: selected ? 2 : (chips.side?.width ?? 1)),
        ),
        child: InkWell(
          borderRadius: radius,
          onTap: onTap,
          child: ConstrainedBox(
            constraints: const BoxConstraints(minHeight: 48),
            child: Padding(
              padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
              child: Row(
                children: [
                  Icon(selected ? Icons.check_circle : Icons.radio_button_unchecked, color: selected ? scheme.primary : scheme.onSurfaceVariant),
                  const SizedBox(width: 12),
                  Expanded(
                    child: Text(
                      text,
                      style: chips.labelStyle?.copyWith(color: selected ? scheme.onSecondaryContainer : scheme.onSurface, fontWeight: selected ? FontWeight.w600 : FontWeight.w500),
                    ),
                  ),
                ],
              ),
            ),
          ),
        ),
      ),
    );
  }
}

/// A tappable heading that shows or hides [child], announced as expanded or collapsed.
class Folded extends StatefulWidget {
  const Folded({super.key, required this.label, required this.child, this.openLabel, this.initiallyOpen = false});
  final String label;
  final String? openLabel;
  final Widget child;
  final bool initiallyOpen;
  @override
  State<Folded> createState() => _FoldedState();
}

class _FoldedState extends State<Folded> {
  late bool _open = widget.initiallyOpen;
  @override
  Widget build(BuildContext context) => AnimatedSize(
    duration: MediaQuery.of(context).disableAnimations ? Duration.zero : const Duration(milliseconds: 200),
    alignment: Alignment.topCenter,
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Semantics(
          expanded: _open,
          child: TextButton.icon(
            style: TextButton.styleFrom(alignment: Alignment.centerLeft),
            onPressed: () => setState(() => _open = !_open),
            icon: Icon(_open ? Icons.expand_less : Icons.expand_more),
            label: Text(_open ? widget.openLabel ?? widget.label : widget.label),
          ),
        ),
        if (_open) ...[const SizedBox(height: LumaSpace.s), widget.child],
      ],
    ),
  );
}

/// For the main button in a dialog's actions: normal width, so Cancel and Save sit side by side (the theme makes
/// filled buttons full width, which is right on pages but stacks dialog buttons).
const dialogAction = ButtonStyle(minimumSize: WidgetStatePropertyAll(Size(88, 48)));

/// An error message with an icon, so the meaning never rests on colour alone. Announced by screen readers as it appears.
class ErrorLine extends StatelessWidget {
  const ErrorLine(this.text, {super.key});
  final String? text;
  @override
  Widget build(BuildContext context) {
    if (text == null || text!.isEmpty) return const SizedBox.shrink();
    final color = Theme.of(context).colorScheme.error;
    return Semantics(
      liveRegion: true,
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Padding(padding: const EdgeInsets.only(top: 2, right: LumaSpace.s), child: ExcludeSemantics(child: Icon(Icons.error_outline, size: 18, color: color))),
          Expanded(child: Text(text!, style: TextStyle(color: color))),
        ],
      ),
    );
  }
}

/// What a page shows before its data arrives: skeleton cards in the page's shape while loading, or a calm panel with
/// the problem and a way to try again.
class LoadState extends StatelessWidget {
  const LoadState({super.key, this.error, this.onRetry, this.cards = 3});
  final String? error;
  final VoidCallback? onRetry;
  final int cards;

  @override
  Widget build(BuildContext context) {
    if (error == null) return Skeleton(cards: cards);
    final scheme = Theme.of(context).colorScheme;
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(LumaSpace.l),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            ExcludeSemantics(child: Icon(Icons.cloud_off_outlined, size: 36, color: scheme.onSurfaceVariant)),
            const SizedBox(height: LumaSpace.m),
            Semantics(liveRegion: true, child: Text(error!, textAlign: TextAlign.center, style: Theme.of(context).textTheme.bodyLarge)),
            if (onRetry != null) ...[
              const SizedBox(height: LumaSpace.l),
              Center(child: FilledButton.tonalIcon(onPressed: onRetry, icon: const Icon(Icons.refresh), label: Text(context.t('retry')))),
            ],
          ],
        ),
      ),
    );
  }
}

/// Grey placeholder cards with a gentle pulse (still when the system asks for reduced motion). Read as "Loading".
class Skeleton extends StatefulWidget {
  const Skeleton({super.key, this.cards = 3});
  final int cards;
  @override
  State<Skeleton> createState() => _SkeletonState();
}

class _SkeletonState extends State<Skeleton> with SingleTickerProviderStateMixin {
  late final AnimationController _pulse = AnimationController(vsync: this, duration: const Duration(milliseconds: 1100));

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    if (MediaQuery.of(context).disableAnimations) {
      _pulse.stop();
      _pulse.value = 1;
    } else if (!_pulse.isAnimating) {
      _pulse.repeat(reverse: true);
    }
  }

  @override
  void dispose() {
    _pulse.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final fill = Theme.of(context).colorScheme.surfaceContainerHighest;
    Widget bar(double widthFactor, double height) => FractionallySizedBox(
      alignment: Alignment.centerLeft,
      widthFactor: widthFactor,
      child: Container(height: height, decoration: BoxDecoration(color: fill, borderRadius: BorderRadius.circular(LumaRadius.s))),
    );
    return Semantics(
      label: context.t('loading'),
      liveRegion: true,
      child: ExcludeSemantics(
        child: FadeTransition(
          opacity: Tween(begin: 0.55, end: 1.0).animate(_pulse),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              for (var i = 0; i < widget.cards; i++)
                Card(
                  child: Padding(
                    padding: const EdgeInsets.all(LumaSpace.l),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        bar(0.4, 14),
                        const SizedBox(height: LumaSpace.m),
                        bar(i == 0 ? 0.7 : 0.9, i == 0 ? 36 : 12),
                        const SizedBox(height: LumaSpace.s),
                        bar(0.6, 12),
                      ],
                    ),
                  ),
                ),
            ],
          ),
        ),
      ),
    );
  }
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
                  label: ChipText(s.t('palette_${p.name}')),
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
