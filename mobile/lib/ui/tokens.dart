import 'package:flutter/material.dart';

/// Luma's design tokens. Screens use these instead of loose numbers so spacing, corners and brand colours stay the
/// same everywhere. Colours that change with the chosen palette come from the theme's ColorScheme; these are the fixed
/// brand values the default "Sage" palette is built from.
abstract final class LumaColors {
  // Light
  static const cream = Color(0xFFFBF7EF); // page background
  static const paper = Color(0xFFFFFDF8); // cards
  static const beige = Color(0xFFE6DCC8); // borders, dividers
  static const beigeSoft = Color(0xFFF2EBDD); // tracks, quiet fills
  static const forest = Color(0xFF2E5E4A); // main actions, links
  static const forestInk = Color(0xFF173A2C); // text on sage
  static const sage = Color(0xFFDDE9DC); // highlight cards
  static const sageSelected = Color(0xFFCFE2CF); // selected options
  static const gold = Color(0xFF8A6A1F); // accent text (badges) — readable on cream
  static const goldSoft = Color(0xFFF3E6C4); // celebration and tip boxes
  static const goldInk = Color(0xFF4A3A10);
  static const ink = Color(0xFF1F2A24); // body text
  static const inkSoft = Color(0xFF4E5A52); // secondary text

  // Dark
  static const night = Color(0xFF111814);
  static const nightCard = Color(0xFF18211C);
  static const nightLine = Color(0xFF3A4A40);
  static const sageLight = Color(0xFFA9CBB0);
  static const sageDeep = Color(0xFF24402F);
  static const sageDeepSelected = Color(0xFF2C4A38);
  static const goldLight = Color(0xFFE3C878);
  static const goldDeep = Color(0xFF4A3C17);
}

/// Spacing scale (logical pixels).
abstract final class LumaSpace {
  static const xs = 4.0;
  static const s = 8.0;
  static const m = 12.0;
  static const l = 16.0;
  static const xl = 24.0;
  static const xxl = 32.0;
}

/// Corner radii.
abstract final class LumaRadius {
  static const s = 8.0; // badges
  static const m = 12.0; // inputs, option rows
  static const l = 18.0; // cards
  static const button = 14.0;
  static const sheet = 24.0;
}
