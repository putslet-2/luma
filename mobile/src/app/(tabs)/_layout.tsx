import { Tabs } from 'expo-router';
import { Text, type ColorValue } from 'react-native';

import { useColors } from '@/components/ui';
import { useSession } from '@/lib/session';

const icon = (glyph: string) =>
  function TabIcon({ color }: { color: ColorValue }) {
    return <Text style={{ color, fontSize: 20 }}>{glyph}</Text>;
  };

export default function TabLayout() {
  const { t } = useSession();
  const c = useColors();
  return (
    <Tabs
      screenOptions={{
        headerShown: false,
        tabBarActiveTintColor: c.primary,
        tabBarInactiveTintColor: c.muted,
        tabBarStyle: { backgroundColor: c.card, borderTopColor: c.border },
      }}>
      <Tabs.Screen name="index" options={{ title: t.tabToday, tabBarIcon: icon('◐') }} />
      <Tabs.Screen name="progress" options={{ title: t.tabProgress, tabBarIcon: icon('↗') }} />
      <Tabs.Screen name="coach" options={{ title: t.tabCoach, tabBarIcon: icon('✦') }} />
      <Tabs.Screen name="settings" options={{ title: t.tabSettings, tabBarIcon: icon('⚙') }} />
    </Tabs>
  );
}
