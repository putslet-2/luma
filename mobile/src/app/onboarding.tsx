import { useState } from 'react';

import { ProfileForm } from '@/components/profile-form';
import { TargetSummary } from '@/components/target-summary';
import { Button, Screen, T } from '@/components/ui';
import { useSession } from '@/lib/session';
import type { Target } from '@/lib/types';

export default function Onboarding() {
  const { t, refresh } = useSession();
  const [target, setTarget] = useState<Target | null>(null);

  if (target) {
    return (
      <Screen>
        <T variant="title" style={{ marginTop: 24 }}>{t.yourTargets}</T>
        <TargetSummary target={target} defaultOpen />
        <Button title={t.continueToApp} onPress={refresh} />
      </Screen>
    );
  }

  return (
    <Screen>
      <T variant="title" style={{ marginTop: 24 }}>{t.aboutYou}</T>
      <ProfileForm onSaved={setTarget} />
    </Screen>
  );
}
