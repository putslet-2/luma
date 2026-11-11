import 'package:flutter/material.dart';

import '../api/api.dart';
import '../state/session.dart';
import '../ui/widgets.dart';

/// Step 1: ask for the email. The server answers the same way whether or not the email has an account.
class ForgotPasswordScreen extends StatefulWidget {
  const ForgotPasswordScreen({super.key, this.initialEmail = ''});
  final String initialEmail;
  @override
  State<ForgotPasswordScreen> createState() => _ForgotPasswordScreenState();
}

class _ForgotPasswordScreenState extends State<ForgotPasswordScreen> {
  late final _email = TextEditingController(text: widget.initialEmail);
  bool _busy = false;
  String? _sentTo, _error;

  Future<void> _send() async {
    final session = context.session;
    final email = _email.text.trim();
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await session.api.forgotPassword(email);
      if (mounted) setState(() => _sentTo = email);
    } on ApiException catch (e) {
      setState(() => _error = session.t(e.status == 429 ? 'tooManyTries' : (e.status == 400 ? 'emailInvalid' : 'genericError')));
    } catch (_) {
      setState(() => _error = session.t('networkError'));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  void _haveCode() => Navigator.of(context).push(MaterialPageRoute<void>(builder: (_) => const ResetPasswordScreen()));

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(),
    body: AppPage(
      title: context.t('forgotTitle'),
      children: [
        if (_sentTo == null)
          Section(
            children: [
              Text(context.t('forgotHelp')),
              TextField(
                controller: _email,
                autofocus: widget.initialEmail.isEmpty,
                keyboardType: TextInputType.emailAddress,
                autofillHints: const [AutofillHints.email],
                decoration: InputDecoration(labelText: context.t('email')),
                onChanged: (_) => setState(() {}),
                onSubmitted: (_) => _email.text.trim().isEmpty || _busy ? null : _send(),
              ),
              ErrorLine(_error),
              FilledButton(
                onPressed: _busy || _email.text.trim().isEmpty ? null : _send,
                child: _busy ? const SizedBox(width: 20, height: 20, child: CircularProgressIndicator(strokeWidth: 2)) : Text(context.t('sendResetLink')),
              ),
            ],
          )
        else
          Semantics(
            liveRegion: true,
            child: Section(
              children: [
                Row(
                  children: [
                    Icon(Icons.mark_email_read_outlined, color: Theme.of(context).colorScheme.primary, size: 32),
                    const SizedBox(width: 12),
                    Expanded(child: Text(context.t('checkYourEmail'), style: Theme.of(context).textTheme.titleMedium)),
                  ],
                ),
                Text(context.t('forgotSent', {'email': _sentTo!})),
                OutlinedButton(onPressed: _busy ? null : _send, child: Text(context.t('sendAgain'))),
                ErrorLine(_error),
              ],
            ),
          ),
        OutlinedButton(onPressed: _haveCode, child: Text(context.t('haveResetCode'))),
        TextButton(onPressed: () => Navigator.of(context).pop(), child: Text(context.t('backToSignIn'))),
      ],
    ),
  );
}

/// Step 2: choose a new password. [code] comes from the email link (web); otherwise the person pastes it.
class ResetPasswordScreen extends StatefulWidget {
  const ResetPasswordScreen({super.key, this.code});
  final String? code;
  @override
  State<ResetPasswordScreen> createState() => _ResetPasswordScreenState();
}

class _ResetPasswordScreenState extends State<ResetPasswordScreen> {
  final _code = TextEditingController();
  final _password = TextEditingController();
  final _confirm = TextEditingController();
  bool _busy = false, _show = false, _linkInvalid = false;
  String? _error;

  String get _codeValue => (widget.code ?? _code.text).trim();
  bool get _mismatch => _confirm.text.isNotEmpty && _confirm.text != _password.text;
  bool get _ready => _codeValue.length >= 20 && _password.text.length >= 10 && _confirm.text == _password.text && !_busy;

  Future<void> _save() async {
    final session = context.session;
    final navigator = Navigator.of(context);
    setState(() {
      _busy = true;
      _error = null;
      _linkInvalid = false;
    });
    try {
      await session.resetPassword(_codeValue, _password.text);
      navigator.popUntil((r) => r.isFirst);
    } on ApiException catch (e) {
      if (!mounted) return;
      setState(() {
        _linkInvalid = e.code == 'reset_link_invalid';
        _error = session.t(_linkInvalid ? 'resetLinkInvalid' : (e.status == 429 ? 'tooManyTries' : 'genericError'));
      });
    } catch (_) {
      if (mounted) setState(() => _error = session.t('networkError'));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  void _newLink() {
    final session = context.session;
    final navigator = Navigator.of(context);
    if (widget.code != null && !navigator.canPop()) {
      // Opened from the email link: go back to the sign-in screen underneath, with "Reset your password" on top.
      session.clearPendingReset();
      navigator.push(MaterialPageRoute<void>(builder: (_) => const ForgotPasswordScreen()));
      return;
    }
    navigator.pushReplacement(MaterialPageRoute<void>(builder: (_) => const ForgotPasswordScreen()));
  }

  @override
  Widget build(BuildContext context) {
    final canPop = Navigator.of(context).canPop();
    return Scaffold(
      appBar: canPop ? AppBar() : null,
      body: AppPage(
        title: context.t('newPasswordTitle'),
        children: [
          Section(
            children: [
              if (widget.code == null)
                TextField(
                  controller: _code,
                  autocorrect: false,
                  enableSuggestions: false,
                  decoration: InputDecoration(labelText: context.t('resetCode'), helperText: context.t('resetCodeHelp'), helperMaxLines: 3),
                  onChanged: (_) => setState(() {}),
                ),
              TextField(
                controller: _password,
                obscureText: !_show,
                autofillHints: const [AutofillHints.newPassword],
                decoration: InputDecoration(labelText: context.t('newPassword'), helperText: context.t('passwordHint')),
                onChanged: (_) => setState(() {}),
              ),
              TextField(
                controller: _confirm,
                obscureText: !_show,
                autofillHints: const [AutofillHints.newPassword],
                decoration: InputDecoration(labelText: context.t('confirmPassword'), errorText: _mismatch ? context.t('passwordsDontMatch') : null),
                onChanged: (_) => setState(() {}),
                onSubmitted: (_) => _ready ? _save() : null,
              ),
              CheckboxListTile(
                contentPadding: EdgeInsets.zero,
                controlAffinity: ListTileControlAffinity.leading,
                value: _show,
                onChanged: (v) => setState(() => _show = v ?? false),
                title: Text(context.t('showPasswords')),
              ),
              Semantics(liveRegion: true, child: ErrorLine(_error)),
              if (_linkInvalid) OutlinedButton(onPressed: _newLink, child: Text(context.t('requestNewLink'))),
              FilledButton(
                onPressed: _ready ? _save : null,
                child: _busy ? const SizedBox(width: 20, height: 20, child: CircularProgressIndicator(strokeWidth: 2)) : Text(context.t('saveNewPassword')),
              ),
            ],
          ),
          if (!canPop) TextButton(onPressed: context.session.clearPendingReset, child: Text(context.t('backToSignIn'))),
        ],
      ),
    );
  }
}
