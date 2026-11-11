import { useFocusEffect, useRouter } from 'expo-router';
import { useCallback, useState } from 'react';
import { Alert, Platform, Share } from 'react-native';

import { Button, Card, Choice, Screen, T, useColors } from '@/components/ui';
import { api } from '@/lib/api';
import { useSession } from '@/lib/session';

export default function Settings() {
  const { t, language, setLanguage, signOut } = useSession();
  const c = useColors();
  const router = useRouter();
  const [aiConsent, setAiConsent] = useState(false);
  const [message, setMessage] = useState('');

  useFocusEffect(useCallback(() => {
    api.consents().then((cs) => setAiConsent(!!cs.find((x) => x.type === 'AiCoach')?.granted)).catch(() => {});
  }, []));

  async function exportData() {
    const json = JSON.stringify(await api.exportData(), null, 2);
    if (Platform.OS === 'web') {
      const url = URL.createObjectURL(new Blob([json], { type: 'application/json' }));
      const a = document.createElement('a');
      a.href = url;
      a.download = 'luma-data-export.json';
      a.click();
      URL.revokeObjectURL(url);
    } else {
      await Share.share({ message: json, title: 'luma-data-export.json' });
    }
    setMessage(t.exported);
  }

  function confirmDelete() {
    const run = async () => {
      await api.deleteAccount();
      await signOut();
    };
    if (Platform.OS === 'web') {
      if (globalThis.confirm?.(t.deleteConfirm)) void run();
      return;
    }
    Alert.alert(t.deleteAccount, t.deleteConfirm, [
      { text: t.cancel, style: 'cancel' },
      { text: t.delete, style: 'destructive', onPress: () => void run() },
    ]);
  }

  return (
    <Screen>
      <T variant="title">{t.tabSettings}</T>
      <Card>
        <Choice label={t.language} value={language} onChange={setLanguage}
          options={[{ value: 'en', label: 'English' }, { value: 'pt-BR', label: 'Português' }]} />
      </Card>
      <Card>
        <T variant="label">{t.account}</T>
        <Button kind="secondary" title={t.editProfile} onPress={() => router.push('/edit-profile')} />
        <Button kind="ghost" title={t.signOut} onPress={signOut} />
      </Card>
      <Card>
        <T variant="label">{t.privacy}</T>
        <Choice label={t.aiCoach} value={aiConsent ? 'on' : 'off'}
          onChange={async (v) => { await api.setConsent('AiCoach', v === 'on'); setAiConsent(v === 'on'); }}
          options={[{ value: 'on', label: t.on }, { value: 'off', label: t.off }]} />
        <Button kind="secondary" title={t.downloadData} onPress={exportData} />
        <Button kind="danger" title={t.deleteAccount} onPress={confirmDelete} />
        {message ? <T color={c.primary}>{message}</T> : null}
      </Card>
      <Card tone="soft">
        <T variant="label">{t.about}</T>
        <T variant="small" color={c.text}>{t.aboutBody}</T>
      </Card>
    </Screen>
  );
}
