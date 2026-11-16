import '../api/models.dart';

/// The one gentle suggestion shown on Home. Each value has `next_<name>` and `next_<name>_why` strings.
enum NextAction { welcomeBack, logBreakfast, logLunch, logDinner, logFirstMeal, addProtein, weighIn, moveABit, reviewDay, onTrack, checkTargets }

/// After this many days without food logged, Home says "welcome back" instead of a plain meal reminder.
const welcomeBackAfterDays = 3;

/// Weigh-ins are suggested at most once a week: a daily number mostly shows water, not progress.
const weighInEveryDays = 7;

/// Picks the next action from what the server returned and the phone's local time. Pure, so it is unit-tested.
///
/// Rules, in order:
/// - Without approved targets, the person is pointed to them (food suggestions would not make sense).
/// - Back after 3+ days without logging and nothing logged yet today: a warm welcome back. Missed days are never counted.
/// - The meal that fits the time of day, when it is not logged yet.
/// - Protein below half its target late in the day, once something is logged.
/// - A weigh-in in the morning, only when the last one is a week old or there is none.
/// - Some movement in the afternoon, when no activity is recorded.
/// - In the evening, reviewing and closing the day.
/// Never a warning, never more than one suggestion.
NextAction nextAction({required Dashboard data, required DateTime now}) {
  final home = data.home ?? const HomeContext();
  final target = data.target;
  if (target == null || !target.approved) return NextAction.checkTargets;

  bool logged(String type) => data.meals.any((m) => m.mealType == type && m.items.isNotEmpty);
  final hour = now.hour;
  final mealsLogged = data.meals.where((m) => m.items.isNotEmpty).length;

  final away = _daysSince(home.lastMealDate, now);
  if (mealsLogged == 0 && away != null && away >= welcomeBackAfterDays) return NextAction.welcomeBack;

  if (hour >= 5 && hour < 11 && !logged('Breakfast')) return NextAction.logBreakfast;
  if (hour >= 11 && hour < 15 && !logged('Lunch')) return mealsLogged == 0 ? NextAction.logFirstMeal : NextAction.logLunch;
  if (hour >= 18 && hour < 22 && !logged('Dinner')) return mealsLogged == 0 ? NextAction.logFirstMeal : NextAction.logDinner;
  if (hour >= 11 && mealsLogged == 0) return NextAction.logFirstMeal;

  final protein = target.protein;
  if (hour >= 16 && protein != null && protein > 0 && data.consumed.protein < protein / 2) return NextAction.addProtein;

  if (hour >= 5 && hour < 11 && !home.weight.weighedToday && _weighInDue(home.weight.latestDate, now)) return NextAction.weighIn;
  if (hour >= 15 && hour < 20 && !home.activityLoggedToday) return NextAction.moveABit;
  if (hour >= 20 && !data.markedComplete) return NextAction.reviewDay;
  return NextAction.onTrack;
}

int? _daysSince(String? date, DateTime now) {
  final d = date == null ? null : DateTime.tryParse(date);
  if (d == null) return null;
  return DateTime(now.year, now.month, now.day).difference(DateTime(d.year, d.month, d.day)).inDays;
}

bool _weighInDue(String? latestDate, DateTime now) {
  if (latestDate == null) return true;
  final last = DateTime.tryParse(latestDate);
  if (last == null) return true;
  final today = DateTime(now.year, now.month, now.day);
  return today.difference(DateTime(last.year, last.month, last.day)).inDays >= weighInEveryDays;
}

/// Morning, afternoon or evening, for the greeting.
String greetingKey(DateTime now) => now.hour >= 5 && now.hour < 12
    ? 'greetMorning'
    : now.hour >= 12 && now.hour < 18
        ? 'greetAfternoon'
        : 'greetEvening';

/// The meal that fits the time of day, used by "Add food" so the person doesn't have to choose first.
String mealForHour(int hour) => hour >= 5 && hour < 11
    ? 'Breakfast'
    : hour >= 11 && hour < 15
        ? 'Lunch'
        : hour >= 18 && hour < 22
            ? 'Dinner'
            : 'Snack';
