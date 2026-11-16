import 'package:flutter/foundation.dart';

/// Bumped whenever something is recorded from the Add menu, a quick action or an Undo, so Home and Food reload even
/// when they are the tab already showing.
final dataVersion = ValueNotifier<int>(0);
