import 'package:flutter/material.dart';

import 'tokens.dart';

/// The app's colour choices. Each has a seed for the normal look, warm surfaces, and its own high-contrast colours
/// (WCAG AAA for text). Chosen in Settings and stored on the device. [sage] is Luma's brand look and the default:
/// cream and beige surfaces, forest-green actions, sage highlights and soft-gold accents. [green] is the earlier mint
/// look, kept for people who chose it.
enum LumaPalette {
  sage(
    seed: Color(0xFF5E8B6E),
    lightSurface: LumaColors.cream,
    darkSurface: LumaColors.night,
    darkCard: LumaColors.nightCard,
    lightCard: LumaColors.paper,
    hcLightPrimary: Color(0xFF1C4434),
    hcDarkPrimary: Color(0xFFC4E6CB),
    hcLightContainer: LumaColors.sage,
    hcDarkContainer: Color(0xFF1C4434),
    hcLightSecondary: LumaColors.sageSelected,
    hcDarkSecondary: Color(0xFF26402F),
    brand: true,
  ),
  green(
    seed: Color(0xFF2F7D6D),
    lightSurface: Color(0xFFFAF7F2),
    darkSurface: Color(0xFF121715),
    darkCard: Color(0xFF1B2220),
    hcLightPrimary: Color(0xFF00473D),
    hcDarkPrimary: Color(0xFF7FF5DD),
    hcLightContainer: Color(0xFFCFF5EC),
    hcDarkContainer: Color(0xFF00473D),
    hcLightSecondary: Color(0xFFB8EADF),
    hcDarkSecondary: Color(0xFF1F3D37),
  ),
  rose(
    seed: Color(0xFFC2577A),
    lightSurface: Color(0xFFFFF8F7),
    darkSurface: Color(0xFF1A1416),
    darkCard: Color(0xFF261D20),
    hcLightPrimary: Color(0xFF6E1A3B),
    hcDarkPrimary: Color(0xFFFFC2D6),
    hcLightContainer: Color(0xFFFFDDE7),
    hcDarkContainer: Color(0xFF5A1430),
  ),
  lavender(
    seed: Color(0xFF8A6CC4),
    lightSurface: Color(0xFFFCF9FF),
    darkSurface: Color(0xFF17151C),
    darkCard: Color(0xFF221F29),
    hcLightPrimary: Color(0xFF3B2773),
    hcDarkPrimary: Color(0xFFDCCFFF),
    hcLightContainer: Color(0xFFEBE1FF),
    hcDarkContainer: Color(0xFF392A66),
  ),
  peach(
    seed: Color(0xFFE07A5F),
    lightSurface: Color(0xFFFFF8F4),
    darkSurface: Color(0xFF1B1513),
    darkCard: Color(0xFF271E1B),
    hcLightPrimary: Color(0xFF6F2A12),
    hcDarkPrimary: Color(0xFFFFC4AE),
    hcLightContainer: Color(0xFFFFDDD1),
    hcDarkContainer: Color(0xFF5A2310),
  ),
  ocean(
    seed: Color(0xFF3F72AF),
    lightSurface: Color(0xFFF8FAFE),
    darkSurface: Color(0xFF12161C),
    darkCard: Color(0xFF1B212A),
    hcLightPrimary: Color(0xFF0B3768),
    hcDarkPrimary: Color(0xFFBFDBFF),
    hcLightContainer: Color(0xFFD6E6FF),
    hcDarkContainer: Color(0xFF13345E),
  );

  const LumaPalette({
    required this.seed,
    required this.lightSurface,
    required this.darkSurface,
    required this.darkCard,
    required this.hcLightPrimary,
    required this.hcDarkPrimary,
    required this.hcLightContainer,
    required this.hcDarkContainer,
    this.hcLightSecondary,
    this.hcDarkSecondary,
    this.lightCard = Colors.white,
    this.brand = false,
  });

  final Color seed, lightSurface, darkSurface, darkCard, lightCard;

  /// Uses the fixed brand colours from [LumaColors] instead of the seed's generated ones.
  final bool brand;
  final Color hcLightPrimary, hcDarkPrimary, hcLightContainer, hcDarkContainer;

  /// Selected-chip background in high contrast; the container colour when not set.
  final Color? hcLightSecondary, hcDarkSecondary;

  static LumaPalette byName(String? name) => LumaPalette.values.where((p) => p.name == name).firstOrNull ?? LumaPalette.sage;
}
