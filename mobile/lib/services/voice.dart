import 'package:flutter/foundation.dart';
import 'package:flutter/services.dart';
import 'package:speech_to_text/speech_recognition_error.dart';
import 'package:speech_to_text/speech_recognition_result.dart';
import 'package:speech_to_text/speech_to_text.dart';

/// Why listening stopped without words.
enum VoiceProblem { notAllowed, unavailable, noSpeech, other }

/// Speech → text, done by the phone (or browser). Luma never receives audio, only the text the person reviews.
/// Replace [VoiceInput.instance] in tests.
abstract class VoiceInput {
  static VoiceInput instance = DeviceVoiceInput();

  /// Starts listening. [onWords] gets the text so far (and again when final); [onDone] when listening ends.
  Future<void> start({
    required String language,
    required void Function(String text, bool isFinal) onWords,
    required VoidCallback onDone,
    required void Function(VoiceProblem problem) onProblem,
  });

  Future<void> stop();
}

/// Maps recognizer error codes to what we tell the person. Phones use `error_*` codes;
/// browsers use the Web Speech API codes (`not-allowed`, `no-speech`, ...). Null = not worth showing.
VoiceProblem? voiceProblemFor(String code, {required bool permanent}) => switch (code) {
  'error_permission' || 'error_speech_recognizer_request_not_authorized' || 'not-allowed' || 'service-not-allowed' => VoiceProblem.notAllowed,
  'error_no_match' || 'error_speech_timeout' || 'no-speech' => VoiceProblem.noSpeech,
  'audio-capture' || 'network' || 'language-not-supported' || 'not supported' || 'speech_not_supported' => VoiceProblem.unavailable,
  _ when permanent => VoiceProblem.other,
  _ => null,
};

class DeviceVoiceInput implements VoiceInput {
  final _speech = SpeechToText();
  void Function(VoiceProblem)? _onProblem;
  VoidCallback? _onDone;
  bool _ready = false;

  Future<bool> _init() async {
    if (_ready) return true;
    _ready = await _speech.initialize(
      onError: (SpeechRecognitionError e) {
        final p = voiceProblemFor(e.errorMsg, permanent: e.permanent);
        if (p != null) _onProblem?.call(p);
      },
      onStatus: (status) {
        if (status == SpeechToText.doneStatus || status == SpeechToText.notListeningStatus) _onDone?.call();
      },
    );
    return _ready;
  }

  @override
  Future<void> start({
    required String language,
    required void Function(String text, bool isFinal) onWords,
    required VoidCallback onDone,
    required void Function(VoiceProblem problem) onProblem,
  }) async {
    _onProblem = onProblem;
    _onDone = onDone;
    bool ok;
    try {
      ok = await _init();
    } catch (_) {
      ok = false;
    }
    if (!ok) {
      // initialize() returns false when the person refuses the microphone or speech recognition.
      onProblem(_speech.hasError && _speech.lastError?.errorMsg != 'error_permission' ? VoiceProblem.unavailable : VoiceProblem.notAllowed);
      return;
    }

    Future<void> listen({required bool onDevice}) => _speech.listen(
      onResult: (SpeechRecognitionResult r) => onWords(r.recognizedWords, r.finalResult),
      listenOptions: SpeechListenOptions(
        localeId: language == 'pt-BR' ? 'pt_BR' : 'en_US',
        listenMode: ListenMode.dictation,
        partialResults: true,
        cancelOnError: true,
        // Keep speech on the phone when it can do that; browsers always use their own service.
        onDevice: onDevice,
        listenFor: const Duration(seconds: 60),
        pauseFor: const Duration(seconds: 4),
      ),
    );

    try {
      await listen(onDevice: !kIsWeb);
    } on PlatformException catch (e) {
      // This phone can't recognise this language on-device: use the phone's standard speech service instead.
      if (e.code == 'onDeviceError') {
        await listen(onDevice: false);
      } else {
        onProblem(VoiceProblem.unavailable);
      }
    } catch (_) {
      onProblem(VoiceProblem.unavailable);
    }
  }

  @override
  Future<void> stop() => _speech.stop();
}
