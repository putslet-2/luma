import 'dart:convert';
import 'dart:io';

import 'trusted_roots.dart';

/// Adds the bundled Let's Encrypt roots to the phone's own list (it only adds; nothing is removed or bypassed).
/// Only Android needs it: older versions lack ISRG Root X2. iOS and desktop already trust both roots.
void trustExtraRoots({bool? android}) {
  if (!(android ?? Platform.isAndroid)) return;
  for (final pem in [isrgRootX1, isrgRootX2]) {
    try {
      SecurityContext.defaultContext.setTrustedCertificatesBytes(utf8.encode(pem));
    } on TlsException {
      // Already present in the context: nothing to do.
    }
  }
}
