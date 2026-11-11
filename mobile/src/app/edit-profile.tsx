import { useEffect, useState } from 'react';
import { ActivityIndicator } from 'react-native';

import { ProfileForm } from '@/components/profile-form';
import { TargetSummary } from '@/components/target-summary';
import { Screen } from '@/components/ui';
import { api } from '@/lib/api';
import type { Profile, Target } from '@/lib/types';

export default function EditProfile() {
  const [profile, setProfile] = useState<Profile | null>(null);
  const [target, setTarget] = useState<Target | null>(null);

  useEffect(() => {
    api.profile().then(setProfile).catch(() => {});
  }, []);

  if (!profile) return <Screen><ActivityIndicator /></Screen>;
  return (
    <Screen>
      {target ? <TargetSummary target={target} defaultOpen /> : null}
      <ProfileForm initial={profile} onSaved={setTarget} />
    </Screen>
  );
}
