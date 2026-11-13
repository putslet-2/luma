import 'dart:convert';

import 'package:http/http.dart' as http;

/// Shaped like the server's responses for the portion guide, food search, comparison and coach.
class FakeTools {
  Map<String, dynamic>? coachReply;

  static Map<String, dynamic> food(String id, String name, {double? fibre = 1.6, bool verified = true, String unit = 'Gram'}) => {
    'id': id,
    'name': name,
    'brand': null,
    'source': verified ? 'TACO' : 'You',
    'sourceCode': verified ? 'taco' : 'user',
    'isVerifiedSource': verified,
    'baseUnit': unit,
    'per100g': {'energyKcal': 128, 'protein': 2.5, 'carbohydrate': 28.1, 'fat': 0.2, 'fibre': fibre},
    'portions': [],
  };

  static final guide = {
    'hands': [
      {'id': 'palm', 'name': 'Palm', 'foodGroup': 'Protein foods', 'roughly': 'Roughly 100–120 g of cooked meat.', 'examples': 'Chicken, fish'},
      {'id': 'fist', 'name': 'Fist', 'foodGroup': 'Vegetables', 'roughly': 'Roughly 1 cup.', 'examples': 'Salad'},
      {'id': 'cupped-hand', 'name': 'Cupped hand', 'foodGroup': 'Carbohydrate foods', 'roughly': 'Roughly half a cup.', 'examples': 'Rice'},
      {'id': 'thumb', 'name': 'Thumb', 'foodGroup': 'Fats', 'roughly': 'Roughly 1 tablespoon.', 'examples': 'Olive oil'},
    ],
    'groups': [
      {
        'id': 'beans',
        'title': 'Beans',
        'items': [
          {
            'id': 'beans',
            'food': 'Beans, cooked',
            'unit': 'Gram',
            'measures': [
              {'measure': 'Ladle', 'name': 'ladle', 'amount': 100, 'isDefault': true},
              {'measure': 'Tablespoon', 'name': 'tablespoon', 'amount': 20, 'isDefault': false},
            ],
          },
        ],
      },
      {
        'id': 'dairy',
        'title': 'Milk, yoghurt and cheese',
        'items': [
          {
            'id': 'milk',
            'food': 'Milk',
            'unit': 'Millilitre',
            'measures': [
              {'measure': 'Glass', 'name': 'glass', 'amount': 200, 'isDefault': true},
            ],
          },
        ],
      },
    ],
    'note': 'These are rough guides, not rules.',
    'lessonId': 'basics-calories',
    'reviewed': false,
  };

  Map<String, dynamic> compare(String a, String b, double amount) {
    final k = amount / 100;
    Map<String, dynamic> side(String id, String name, double kcal, double? fibre) => {
      'food': food(id, name, fibre: fibre),
      'values': {'energyKcal': (kcal * k).round(), 'protein': 2.5 * k, 'carbohydrate': 28.1 * k, 'fat': 0.2 * k, 'fibre': fibre == null ? null : fibre * k},
    };
    return {
      'amount': amount,
      'sameUnit': true,
      'a': side(a, a == 'rice' ? 'Rice, cooked' : 'Beans, cooked', a == 'rice' ? 128 : 76, a == 'rice' ? null : 8.5),
      'b': side(b, b == 'rice' ? 'Rice, cooked' : 'Beans, cooked', b == 'rice' ? 128 : 76, b == 'rice' ? null : 8.5),
      'sentences': [
        {'code': 'compare_energy_more', 'text': 'Rice, cooked has about 52 kcal more than Beans, cooked in ${amount.round()} g.'},
        {'code': 'compare_context', 'text': 'No food is good or bad on its own. What matters is how it fits into your day.'},
      ],
    };
  }

  http.Response? handle(http.Request req) {
    final path = req.url.path;
    final q = req.url.queryParameters;
    Object? body;
    if (path == '/api/learn/portion-guide') {
      body = guide;
    } else if (path == '/api/foods/search') {
      body = [food('rice', 'Rice, cooked', fibre: null), food('beans', 'Beans, cooked', fibre: 8.5)];
    } else if (path == '/api/foods/compare') {
      body = compare(q['a']!, q['b']!, double.parse(q['amount'] ?? '100'));
    } else if (path == '/api/consents') {
      body = [
        {'type': 'AiCoach', 'granted': true},
      ];
    } else if (path == '/api/coach/messages') {
      body = coachReply;
    } else if (path == '/api/membership') {
      body = {'plan': 'Free', 'showAds': false};
    }
    return body == null ? null : http.Response(jsonEncode(body), 200, headers: {'content-type': 'application/json; charset=utf-8'});
  }
}
