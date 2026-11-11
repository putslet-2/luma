import 'dart:io' show Platform;

import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:google_mobile_ads/google_mobile_ads.dart';

/// Ad unit IDs. Defaults are Google's official TEST units, which never pay out — replace via
/// --dart-define=ADMOB_BANNER_IOS=… / ADMOB_BANNER_ANDROID=… for production.
const _bannerIos = String.fromEnvironment('ADMOB_BANNER_IOS', defaultValue: 'ca-app-pub-3940256099942544/2934735716');
const _bannerAndroid = String.fromEnvironment('ADMOB_BANNER_ANDROID', defaultValue: 'ca-app-pub-3940256099942544/6300978111');

class Ads {
  static bool _started = false;

  static bool get supported => !kIsWeb && (Platform.isIOS || Platform.isAndroid);

  /// Family-safe content only. Sensitive categories (weight loss, diet supplements, dating, gambling, alcohol)
  /// must also be blocked in the AdMob console — see README.
  static Future<void> start() async {
    if (!supported || _started) return;
    _started = true;
    await MobileAds.instance.initialize();
    await MobileAds.instance.updateRequestConfiguration(RequestConfiguration(maxAdContentRating: MaxAdContentRating.g));
  }
}

/// A small banner for free members. Always non-personalised: no ad tracking, and no health data is ever sent.
/// Shows nothing on web, for Premium members, or when the server says ads are not appropriate.
class AdBanner extends StatefulWidget {
  const AdBanner({super.key, required this.show});
  final bool show;
  @override
  State<AdBanner> createState() => _AdBannerState();
}

class _AdBannerState extends State<AdBanner> {
  BannerAd? _ad;
  bool _loaded = false;

  @override
  void initState() {
    super.initState();
    _maybeLoad();
  }

  @override
  void didUpdateWidget(AdBanner old) {
    super.didUpdateWidget(old);
    if (widget.show != old.show) widget.show ? _maybeLoad() : _dispose();
  }

  Future<void> _maybeLoad() async {
    if (!widget.show || !Ads.supported || _ad != null) return;
    await Ads.start();
    final ad = BannerAd(
      size: AdSize.banner,
      adUnitId: Platform.isIOS ? _bannerIos : _bannerAndroid,
      request: const AdRequest(nonPersonalizedAds: true),
      listener: BannerAdListener(
        onAdLoaded: (_) => mounted ? setState(() => _loaded = true) : null,
        onAdFailedToLoad: (ad, _) {
          ad.dispose();
          if (mounted) setState(() => _ad = null);
        },
      ),
    );
    setState(() => _ad = ad);
    await ad.load();
  }

  void _dispose() {
    _ad?.dispose();
    setState(() {
      _ad = null;
      _loaded = false;
    });
  }

  @override
  void dispose() {
    _ad?.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final ad = _ad;
    if (!widget.show || ad == null || !_loaded) return const SizedBox.shrink();
    return Center(
      child: SizedBox(
        width: ad.size.width.toDouble(),
        height: ad.size.height.toDouble(),
        child: AdWidget(ad: ad),
      ),
    );
  }
}
