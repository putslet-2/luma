import { useState } from 'react';
import { View } from 'react-native';

import { Button, Card, Choice, ErrorText, Field, Screen, T, useColors } from '@/components/ui';
import { ApiError } from '@/lib/api';
import { useSession } from '@/lib/session';

export default function SignIn() {
  const { t, signIn, language, setLanguage } = useSession();
  const c = useColors();
  const [mode, setMode] = useState<'login' | 'register'>('register');
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);

  async function submit() {
    setBusy(true);
    setError('');
    try {
      await signIn(email, password, mode);
    } catch (e) {
      if (e instanceof ApiError) {
        setError(e.code === 'invalid_credentials' ? t.invalidCredentials : e.code === 'email_in_use' ? t.emailInUse : t.genericError);
      } else {
        setError(t.networkError);
      }
    } finally {
      setBusy(false);
    }
  }

  return (
    <Screen>
      <View style={{ gap: 6, marginTop: 32 }}>
        <T variant="display" color={c.primary}>{t.appName}</T>
        <T color={c.muted}>{t.tagline}</T>
      </View>
      <Choice value={language} onChange={setLanguage} options={[{ value: 'en', label: 'English' }, { value: 'pt-BR', label: 'Português' }]} />
      <Card>
        <T variant="heading">{mode === 'register' ? t.createAccount : t.signIn}</T>
        <Field label={t.email} value={email} onChangeText={setEmail} autoCapitalize="none" keyboardType="email-address" autoComplete="email" />
        <Field label={t.password} value={password} onChangeText={setPassword} secureTextEntry
          hint={mode === 'register' ? t.passwordHint : undefined} autoComplete={mode === 'register' ? 'new-password' : 'current-password'} />
        <ErrorText>{error}</ErrorText>
        <Button title={mode === 'register' ? t.createAccount : t.signIn} onPress={submit} loading={busy}
          disabled={!email || password.length < (mode === 'register' ? 10 : 1)} />
        <Button kind="ghost" title={mode === 'register' ? t.haveAccount : t.noAccount} onPress={() => setMode(mode === 'register' ? 'login' : 'register')} />
      </Card>
    </Screen>
  );
}
