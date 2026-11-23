import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:luma/net/tls_setup_io.dart';
import 'package:luma/net/trusted_roots.dart';

void main() {
  test('the bundled Let\'s Encrypt roots are valid certificates', () {
    for (final pem in [isrgRootX1, isrgRootX2]) {
      expect(pem.trim(), startsWith('-----BEGIN CERTIFICATE-----'));
      // Throws if the PEM is damaged.
      SecurityContext(withTrustedRoots: false).setTrustedCertificatesBytes(utf8.encode(pem));
    }
  });

  test('adding the roots twice does not crash start-up', () {
    trustExtraRoots(android: true);
    trustExtraRoots(android: true);
  });
}
