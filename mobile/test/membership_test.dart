import 'package:flutter_test/flutter_test.dart';
import 'package:luma/api/api.dart';
import 'package:luma/screens/log_meal.dart';
import 'package:luma/state/session.dart';

void main() {
  Session session(Map<String, dynamic>? membership) => Session(Api())..membership = membership;

  test('free members see how many AI uses are left', () {
    final s = session({
      'plan': 'Free',
      'showAds': true,
      'allowances': [
        {'feature': 'PhotoAnalysis', 'used': 1, 'limit': 3, 'remaining': 2, 'resetsOn': '2026-11-16'},
        {'feature': 'CoachMessage', 'used': 5, 'limit': 5, 'remaining': 0, 'resetsOn': '2026-11-16'},
      ],
    });
    expect(allowanceText(s, 'PhotoAnalysis', 'photosLeft'), '2 of 3 free photo analyses left this week');
    expect(allowanceText(s, 'CoachMessage', 'coachLeft'), '0 of 5 free coach messages left this week');
    expect(s.isPremium, isFalse);
    expect(s.showAds, isTrue);
  });

  test('premium members see no counters and no ads', () {
    final s = session({
      'plan': 'Premium',
      'showAds': false,
      'allowances': [
        {'feature': 'PhotoAnalysis', 'used': 12, 'limit': null, 'remaining': null, 'resetsOn': '2026-11-16'},
      ],
    });
    expect(allowanceText(s, 'PhotoAnalysis', 'photosLeft'), isNull);
    expect(s.isPremium, isTrue);
    expect(s.showAds, isFalse);
  });

  test('before membership loads, no ads are shown', () => expect(session(null).showAds, isFalse));
}
