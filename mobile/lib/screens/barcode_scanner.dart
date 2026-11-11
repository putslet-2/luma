import 'package:flutter/material.dart';
import 'package:mobile_scanner/mobile_scanner.dart';

import '../state/session.dart';

/// Product barcodes (EAN/UPC) only, so QR codes and others are ignored.
const _productFormats = [BarcodeFormat.ean13, BarcodeFormat.ean8, BarcodeFormat.upcA, BarcodeFormat.upcE];

/// Opens the camera and returns the first product barcode it sees, or null if the person goes back.
/// The camera image stays on the phone; only the number is used.
class BarcodeScannerScreen extends StatefulWidget {
  const BarcodeScannerScreen({super.key});
  @override
  State<BarcodeScannerScreen> createState() => _BarcodeScannerScreenState();
}

class _BarcodeScannerScreenState extends State<BarcodeScannerScreen> {
  final _controller = MobileScannerController(formats: _productFormats, detectionSpeed: DetectionSpeed.noDuplicates);
  bool _done = false;

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  void _onDetect(BarcodeCapture capture) {
    if (_done) return;
    for (final b in capture.barcodes) {
      final code = b.rawValue;
      if (code != null && RegExp(r'^\d{6,14}$').hasMatch(code)) {
        _done = true;
        Navigator.of(context).pop(code);
        return;
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    return Scaffold(
      appBar: AppBar(
        title: Text(context.t('scanBarcode')),
        actions: [IconButton(tooltip: context.t('torch'), icon: const Icon(Icons.flashlight_on_outlined), onPressed: () => _controller.toggleTorch())],
      ),
      body: Column(
        children: [
          Expanded(
            child: Stack(
              fit: StackFit.expand,
              children: [
                MobileScanner(
                  controller: _controller,
                  onDetect: _onDetect,
                  errorBuilder: (context, error) => Container(
                    color: scheme.surface,
                    padding: const EdgeInsets.all(24),
                    alignment: Alignment.center,
                    child: Text(
                      context.t(error.errorCode == MobileScannerErrorCode.permissionDenied ? 'cameraPermissionDenied' : 'cameraUnavailable'),
                      textAlign: TextAlign.center,
                    ),
                  ),
                ),
                // Aiming frame: decorative, hidden from screen readers.
                ExcludeSemantics(
                  child: Center(
                    child: Container(
                      width: 280,
                      height: 160,
                      decoration: BoxDecoration(
                        border: Border.all(color: Colors.white, width: 3),
                        borderRadius: BorderRadius.circular(16),
                      ),
                    ),
                  ),
                ),
              ],
            ),
          ),
          SafeArea(
            top: false,
            child: Padding(
              padding: const EdgeInsets.all(16),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  Text(context.t('scanHelp'), textAlign: TextAlign.center),
                  const SizedBox(height: 12),
                  OutlinedButton(onPressed: () => Navigator.of(context).pop(), child: Text(context.t('typeNumberInstead'))),
                ],
              ),
            ),
          ),
        ],
      ),
    );
  }
}
