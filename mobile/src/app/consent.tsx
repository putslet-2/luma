import { useState } from 'react';

import { Button, Card, Check, ErrorText, Screen, T } from '@/components/ui';
import { api } from '@/lib/api';
import { useSession } from '@/lib/session';

export default function Consent() {
  const { t, refresh, signOut } = useSession();
  const [agreed, setAgreed] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');

  async function next() {
    setBusy(true);
    try {
      await api.setConsent('HealthDataProcessing', true);
      await refresh();
    } catch {
      setError(t.genericError);
      setBusy(false);
    }
  }

  return (
    <Screen>
      <T variant="title" style={{ marginTop: 24 }}>{t.consentTitle}</T>
      <Card>
        <T>{t.consentBody}</T>
        <Check label={t.consentAgree} checked={agreed} onToggle={() => setAgreed(!agreed)} />
      </Card>
      <ErrorText>{error}</ErrorText>
      <Button title={t.consentContinue} onPress={next} disabled={!agreed} loading={busy} />
      <Button kind="ghost" title={t.signOut} onPress={signOut} />
    </Screen>
  );
}
