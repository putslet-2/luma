import 'dart:io' show Platform;

import 'package:flutter/foundation.dart';
import 'package:flutter/services.dart';
import 'package:purchases_flutter/purchases_flutter.dart';

/// RevenueCat public SDK keys (safe to ship in the app; they cannot grant access by themselves).
/// Pass with --dart-define=REVENUECAT_APPLE_KEY=appl_… / REVENUECAT_GOOGLE_KEY=goog_…
const _appleKey = String.fromEnvironment('REVENUECAT_APPLE_KEY');
const _googleKey = String.fromEnvironment('REVENUECAT_GOOGLE_KEY');

enum PurchaseOutcome { purchased, cancelled, failed, unavailable }

/// In-app subscriptions through RevenueCat. Premium itself is decided by Luma's server (from RevenueCat
/// webhooks); the app only starts purchases and restores. Not available on web.
class Billing {
  static bool _configured = false;

  static String get _key {
    if (kIsWeb) return '';
    if (Platform.isIOS || Platform.isMacOS) return _appleKey;
    if (Platform.isAndroid) return _googleKey;
    return '';
  }

  static bool get available => !kIsWeb && _key.isNotEmpty;

  /// Links the store account to the Luma user, so webhooks name the right person.
  static Future<void> logIn(String userId) async {
    if (!available) return;
    try {
      if (!_configured) {
        await Purchases.configure(PurchasesConfiguration(_key)..appUserID = userId);
        _configured = true;
      } else {
        await Purchases.logIn(userId);
      }
    } on PlatformException catch (e) {
      debugPrint('RevenueCat configure failed: ${e.code}');
    }
  }

  static Future<void> logOut() async {
    if (!_configured) return;
    try {
      await Purchases.logOut();
    } on PlatformException {
      // anonymous already
    }
  }

  static Future<List<Package>> packages() async {
    if (!available || !_configured) return [];
    try {
      return (await Purchases.getOfferings()).current?.availablePackages ?? [];
    } on PlatformException {
      return [];
    }
  }

  static Future<PurchaseOutcome> buy(Package package) async {
    if (!available) return PurchaseOutcome.unavailable;
    try {
      await Purchases.purchase(PurchaseParams.package(package));
      return PurchaseOutcome.purchased;
    } on PlatformException catch (e) {
      return PurchasesErrorHelper.getErrorCode(e) == PurchasesErrorCode.purchaseCancelledError ? PurchaseOutcome.cancelled : PurchaseOutcome.failed;
    }
  }

  static Future<bool> restore() async {
    if (!available || !_configured) return false;
    try {
      await Purchases.restorePurchases();
      return true;
    } on PlatformException {
      return false;
    }
  }
}
