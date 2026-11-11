import type { ReactNode } from 'react';
import {
  ActivityIndicator, Pressable, ScrollView, StyleSheet, Text, TextInput, useColorScheme, View,
  type TextInputProps, type TextStyle, type ViewStyle,
} from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';

const palette = {
  light: {
    bg: '#FAF7F2', card: '#FFFFFF', text: '#1F2A27', muted: '#5E6B66', border: '#E6E0D6',
    primary: '#2F7D6D', primaryText: '#FFFFFF', soft: '#E4F1EC', accent: '#C9803D', danger: '#B3443A', track: '#EEE8DE',
  },
  dark: {
    bg: '#121715', card: '#1B2220', text: '#ECF1EE', muted: '#A3B0AA', border: '#2C3532',
    primary: '#6CC3AE', primaryText: '#0D1A16', soft: '#1F3530', accent: '#E3A468', danger: '#E07B70', track: '#28312E',
  },
};

export type Palette = typeof palette.light;

export function useColors(): Palette {
  return palette[useColorScheme() === 'dark' ? 'dark' : 'light'];
}

export function Screen({ children, scroll = true }: { children: ReactNode; scroll?: boolean }) {
  const c = useColors();
  const inner = <View style={styles.inner}>{children}</View>;
  return (
    <SafeAreaView style={{ flex: 1, backgroundColor: c.bg }} edges={['top', 'left', 'right']}>
      {scroll ? <ScrollView contentContainerStyle={styles.scroll} keyboardShouldPersistTaps="handled">{inner}</ScrollView> : inner}
    </SafeAreaView>
  );
}

export function Card({ children, style, tone }: { children: ReactNode; style?: ViewStyle; tone?: 'soft' }) {
  const c = useColors();
  return (
    <View style={[styles.card, { backgroundColor: tone === 'soft' ? c.soft : c.card, borderColor: c.border }, style]}>{children}</View>
  );
}

export function T({ children, variant = 'body', style, color }: {
  children: ReactNode; variant?: 'display' | 'title' | 'heading' | 'body' | 'small' | 'label'; style?: TextStyle; color?: string;
}) {
  const c = useColors();
  return <Text style={[styles[variant], { color: color ?? (variant === 'small' || variant === 'label' ? c.muted : c.text) }, style]}>{children}</Text>;
}

export function Button({ title, onPress, kind = 'primary', disabled, loading, style }: {
  title: string; onPress: () => void; kind?: 'primary' | 'secondary' | 'ghost' | 'danger'; disabled?: boolean; loading?: boolean; style?: ViewStyle;
}) {
  const c = useColors();
  const bg = kind === 'primary' ? c.primary : kind === 'danger' ? c.danger : kind === 'secondary' ? c.soft : 'transparent';
  const fg = kind === 'primary' ? c.primaryText : kind === 'danger' ? '#fff' : c.primary;
  return (
    <Pressable
      accessibilityRole="button"
      onPress={onPress}
      disabled={disabled || loading}
      style={({ pressed }) => [styles.button, { backgroundColor: bg, opacity: disabled ? 0.5 : pressed ? 0.8 : 1 }, style]}>
      {loading ? <ActivityIndicator color={fg} /> : <Text style={[styles.buttonText, { color: fg }]}>{title}</Text>}
    </Pressable>
  );
}

export function Field({ label, hint, ...props }: TextInputProps & { label: string; hint?: string }) {
  const c = useColors();
  return (
    <View style={{ gap: 6, flex: 1 }}>
      <T variant="label">{label}</T>
      <TextInput
        placeholderTextColor={c.muted}
        {...props}
        style={[styles.input, { borderColor: c.border, color: c.text, backgroundColor: c.card }, props.style]}
      />
      {hint ? <T variant="small">{hint}</T> : null}
    </View>
  );
}

export function Choice<V extends string>({ label, options, value, onChange, help }: {
  label?: string; options: { value: V; label: string }[]; value: V | null; onChange: (v: V) => void; help?: string;
}) {
  const c = useColors();
  return (
    <View style={{ gap: 8 }}>
      {label ? <T variant="label">{label}</T> : null}
      {help ? <T variant="small">{help}</T> : null}
      <View style={styles.chips}>
        {options.map((o) => {
          const selected = o.value === value;
          return (
            <Pressable
              key={o.value}
              accessibilityRole="radio"
              accessibilityState={{ selected }}
              onPress={() => onChange(o.value)}
              style={[styles.chip, { borderColor: selected ? c.primary : c.border, backgroundColor: selected ? c.soft : c.card }]}>
              <Text style={{ color: selected ? c.primary : c.text, fontWeight: selected ? '600' : '400' }}>{o.label}</Text>
            </Pressable>
          );
        })}
      </View>
    </View>
  );
}

export function Check({ label, checked, onToggle }: { label: string; checked: boolean; onToggle: () => void }) {
  const c = useColors();
  return (
    <Pressable accessibilityRole="checkbox" accessibilityState={{ checked }} onPress={onToggle} style={styles.checkRow}>
      <View style={[styles.box, { borderColor: checked ? c.primary : c.border, backgroundColor: checked ? c.primary : 'transparent' }]}>
        {checked ? <Text style={{ color: c.primaryText, fontWeight: '700' }}>✓</Text> : null}
      </View>
      <Text style={{ color: c.text, flex: 1, fontSize: 15 }}>{label}</Text>
    </Pressable>
  );
}

/** Neutral progress: no red "over" state. Bar simply fills; the label carries the numbers. */
export function Progress({ label, consumed, target, unit = 'g' }: { label: string; consumed: number; target: number | null; unit?: string }) {
  const c = useColors();
  const pct = target ? Math.min(1, consumed / target) : 0;
  return (
    <View style={{ gap: 6 }}>
      <View style={styles.rowBetween}>
        <T variant="label" color={c.text}>{label}</T>
        <T variant="small">{Math.round(consumed)}{target != null ? ` / ${target}` : ''} {unit}</T>
      </View>
      <View style={[styles.track, { backgroundColor: c.track }]}>
        <View style={[styles.fill, { width: `${pct * 100}%`, backgroundColor: c.primary }]} />
      </View>
    </View>
  );
}

export function Badge({ text, tone = 'muted' }: { text: string; tone?: 'muted' | 'accent' | 'primary' }) {
  const c = useColors();
  const color = tone === 'accent' ? c.accent : tone === 'primary' ? c.primary : c.muted;
  return (
    <View style={[styles.badge, { borderColor: color }]}>
      <Text style={{ color, fontSize: 12, fontWeight: '600' }}>{text}</Text>
    </View>
  );
}

export function Row({ children, style }: { children: ReactNode; style?: ViewStyle }) {
  return <View style={[styles.row, style]}>{children}</View>;
}

export function ErrorText({ children }: { children: ReactNode }) {
  const c = useColors();
  return children ? <T variant="small" color={c.danger}>{children}</T> : null;
}

const styles = StyleSheet.create({
  scroll: { flexGrow: 1 },
  inner: { padding: 16, gap: 16, width: '100%', maxWidth: 640, alignSelf: 'center', flexGrow: 1 },
  card: { borderRadius: 18, padding: 16, gap: 12, borderWidth: StyleSheet.hairlineWidth },
  display: { fontSize: 44, fontWeight: '700', letterSpacing: -1 },
  title: { fontSize: 26, fontWeight: '700' },
  heading: { fontSize: 18, fontWeight: '600' },
  body: { fontSize: 15, lineHeight: 22 },
  small: { fontSize: 13, lineHeight: 18 },
  label: { fontSize: 13, fontWeight: '600', textTransform: 'uppercase', letterSpacing: 0.4 },
  button: { borderRadius: 14, paddingVertical: 14, paddingHorizontal: 18, alignItems: 'center', justifyContent: 'center' },
  buttonText: { fontSize: 16, fontWeight: '600' },
  input: { borderWidth: 1, borderRadius: 12, paddingHorizontal: 12, paddingVertical: 12, fontSize: 16 },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
  chip: { borderWidth: 1, borderRadius: 999, paddingVertical: 8, paddingHorizontal: 14 },
  checkRow: { flexDirection: 'row', alignItems: 'center', gap: 12, paddingVertical: 6 },
  box: { width: 24, height: 24, borderRadius: 7, borderWidth: 2, alignItems: 'center', justifyContent: 'center' },
  rowBetween: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'baseline' },
  row: { flexDirection: 'row', gap: 12, alignItems: 'center' },
  track: { height: 10, borderRadius: 5, overflow: 'hidden' },
  fill: { height: '100%', borderRadius: 5 },
  badge: { borderWidth: 1, borderRadius: 999, paddingHorizontal: 8, paddingVertical: 2, alignSelf: 'flex-start' },
});
