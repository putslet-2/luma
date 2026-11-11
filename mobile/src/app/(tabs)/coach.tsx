import { useFocusEffect } from 'expo-router';
import { useCallback, useState } from 'react';
import { ActivityIndicator, View } from 'react-native';

import { Button, Card, ErrorText, Field, Row, Screen, T, useColors } from '@/components/ui';
import { api, today } from '@/lib/api';
import { useSession } from '@/lib/session';

interface Msg { fromUser: boolean; text: string }

export default function Coach() {
  const { t } = useSession();
  const c = useColors();
  const [consent, setConsent] = useState<boolean | null>(null);
  const [messages, setMessages] = useState<Msg[]>([]);
  const [input, setInput] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');

  useFocusEffect(useCallback(() => {
    api.consents().then((cs) => setConsent(!!cs.find((x) => x.type === 'AiCoach')?.granted)).catch(() => setConsent(false));
  }, []));

  async function send() {
    const text = input.trim();
    if (!text) return;
    const next = [...messages, { fromUser: true, text }];
    setMessages(next);
    setInput('');
    setBusy(true);
    setError('');
    try {
      // The conversation stays on the device; only the last 20 turns are sent.
      const res = await api.coach(next.slice(-20), today());
      setMessages([...next, { fromUser: false, text: res.reply }]);
    } catch {
      setError(t.networkError);
    } finally {
      setBusy(false);
    }
  }

  if (consent === null) return <Screen><ActivityIndicator /></Screen>;

  if (!consent) {
    return (
      <Screen>
        <T variant="title">{t.coachConsentTitle}</T>
        <Card><T>{t.coachConsentBody}</T></Card>
        <Button title={t.enableCoach} onPress={async () => { await api.setConsent('AiCoach', true); setConsent(true); }} />
      </Screen>
    );
  }

  return (
    <Screen>
      <T variant="title">{t.tabCoach}</T>
      <Card tone="soft"><T>{t.coachIntro}</T></Card>
      {messages.map((m, i) => (
        <View key={i} style={{ alignItems: m.fromUser ? 'flex-end' : 'flex-start' }}>
          <View style={{
            maxWidth: '85%', borderRadius: 16, padding: 12,
            backgroundColor: m.fromUser ? c.primary : c.card, borderColor: c.border, borderWidth: m.fromUser ? 0 : 1,
          }}>
            <T color={m.fromUser ? c.primaryText : c.text}>{m.text}</T>
          </View>
        </View>
      ))}
      {busy ? <T variant="small">{t.thinking}</T> : null}
      <ErrorText>{error}</ErrorText>
      <Row>
        <Field label="" placeholder={t.askCoach} value={input} onChangeText={setInput} onSubmitEditing={send} multiline />
        <Button title={t.send} onPress={send} disabled={busy || !input.trim()} style={{ alignSelf: 'flex-end' }} />
      </Row>
    </Screen>
  );
}
