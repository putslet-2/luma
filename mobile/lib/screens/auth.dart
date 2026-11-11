import 'package:flutter/material.dart';

import '../api/api.dart';
import '../state/session.dart';
import '../ui/widgets.dart';
import 'password_reset.dart';

class SignInScreen extends StatefulWidget {
  const SignInScreen({super.key});
  @override
  State<SignInScreen> createState() => _SignInScreenState();
}

class _SignInScreenState extends State<SignInScreen> {
  final _email = TextEditingController();
  final _password = TextEditingController();
  bool _register = true, _busy = false;
  String? _error;

  Future<void> _submit() async {
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await context.session.signIn(_email.text.trim(), _password.text, register: _register);
    } on ApiException catch (e) {
      setState(
        () => _error = context.session.t(
          e.code == 'invalid_credentials'
              ? 'invalidCredentials'
              : e.code == 'email_in_use'
              ? 'emailInUse'
              : 'genericError',
        ),
      );
    } catch (_) {
      setState(() => _error = context.session.t('networkError'));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final session = context.session;
    final primary = Theme.of(context).colorScheme.primary;
    return Scaffold(
      body: AppPage(
        children: [
          const SizedBox(height: 24),
          Text(
            context.t('appName'),
            style: Theme.of(context).textTheme.displayMedium?.copyWith(color: primary, fontWeight: FontWeight.w700),
          ),
          Muted(context.t('tagline')),
          Choice<String>(options: const {'en': 'English', 'pt-BR': 'Português'}, value: session.language, onChanged: session.setLanguage),
          const DisplayControls(compact: true),
          Section(
            children: [
              Text(context.t(_register ? 'createAccount' : 'signIn'), style: Theme.of(context).textTheme.titleLarge),
              TextField(
                controller: _email,
                keyboardType: TextInputType.emailAddress,
                autofillHints: const [AutofillHints.email],
                decoration: InputDecoration(labelText: context.t('email')),
                onChanged: (_) => setState(() {}),
              ),
              TextField(
                controller: _password,
                obscureText: true,
                autofillHints: [_register ? AutofillHints.newPassword : AutofillHints.password],
                decoration: InputDecoration(labelText: context.t('password'), helperText: _register ? context.t('passwordHint') : null),
                onChanged: (_) => setState(() {}),
              ),
              if (!_register)
                Align(
                  alignment: AlignmentDirectional.centerStart,
                  child: TextButton(
                    onPressed: () =>
                        Navigator.of(context).push(MaterialPageRoute<void>(builder: (_) => ForgotPasswordScreen(initialEmail: _email.text.trim()))),
                    child: Text(context.t('forgotPassword')),
                  ),
                ),
              ErrorLine(_error),
              FilledButton(
                onPressed: _busy || _email.text.trim().isEmpty || _password.text.length < (_register ? 10 : 1) ? null : _submit,
                child: _busy
                    ? const SizedBox(width: 20, height: 20, child: CircularProgressIndicator(strokeWidth: 2))
                    : Text(context.t(_register ? 'createAccount' : 'signIn')),
              ),
              TextButton(onPressed: () => setState(() => _register = !_register), child: Text(context.t(_register ? 'haveAccount' : 'noAccount'))),
            ],
          ),
        ],
      ),
    );
  }
}

class ConsentScreen extends StatefulWidget {
  const ConsentScreen({super.key});
  @override
  State<ConsentScreen> createState() => _ConsentScreenState();
}

class _ConsentScreenState extends State<ConsentScreen> {
  bool _agreed = false, _busy = false;
  String? _error;

  @override
  Widget build(BuildContext context) => Scaffold(
    body: AppPage(
      title: context.t('consentTitle'),
      children: [
        Section(
          children: [
            Text(context.t('consentBody')),
            CheckboxListTile(
              contentPadding: EdgeInsets.zero,
              controlAffinity: ListTileControlAffinity.leading,
              value: _agreed,
              onChanged: (v) => setState(() => _agreed = v ?? false),
              title: Text(context.t('consentAgree')),
            ),
          ],
        ),
        ErrorLine(_error),
        FilledButton(
          onPressed: !_agreed || _busy
              ? null
              : () async {
                  setState(() => _busy = true);
                  try {
                    await context.api.setConsent('HealthDataProcessing', true);
                    if (context.mounted) await context.session.refresh();
                  } catch (_) {
                    setState(() {
                      _error = context.session.t('genericError');
                      _busy = false;
                    });
                  }
                },
          child: Text(context.t('consentContinue')),
        ),
        TextButton(onPressed: context.session.signOut, child: Text(context.t('signOut'))),
      ],
    ),
  );
}
