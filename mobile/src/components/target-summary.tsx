import { useState } from 'react';
import { Pressable, View } from 'react-native';

import { useSession } from '@/lib/session';
import type { Target } from '@/lib/types';

import { Badge, Card, Row, T, useColors } from './ui';

/** Shows targets (or the safety / missing-data message) exactly as the backend returned them. */
export function TargetSummary({ target, defaultOpen = false }: { target: Target; defaultOpen?: boolean }) {
  const { t } = useSession();
  const c = useColors();
  const [open, setOpen] = useState(defaultOpen);
  const approved = target.safetyStatus === 'Approved' && target.dailyCalories != null;

  return (
    <Card>
      {approved ? (
        <>
          <T variant="label">{t.yourTargets}</T>
          <T variant="display" color={c.primary}>{target.dailyCalories} <T variant="heading" color={c.muted}>kcal</T></T>
          <T variant="small">{t.range}: {target.minimumCaloriesInRange}–{target.maximumCaloriesInRange} kcal · {t.rangeNote}</T>
          <Row style={{ flexWrap: 'wrap' }}>
            <Macro label={t.protein} value={target.proteinGrams} />
            <Macro label={t.carbohydrate} value={target.carbohydrateGrams} />
            <Macro label={t.fat} value={target.fatGrams} />
            <Macro label={t.fibre} value={target.fibreGrams} />
          </Row>
        </>
      ) : (
        <T variant="heading">{target.safetyStatus === 'ReferralRecommended' ? t.noTargetTitle : t.needMoreInfo}</T>
      )}
      {!target.ruleSetClinicallyReviewed && approved ? <Badge text={t.provisional} tone="accent" /> : null}

      {approved ? (
        <Pressable onPress={() => setOpen(!open)} accessibilityRole="button">
          <T color={c.primary} style={{ fontWeight: '600' }}>{open ? '▾' : '▸'} {t.whyTheseTargets}</T>
        </Pressable>
      ) : null}
      {(open || !approved) && (
        <View style={{ gap: 8 }}>
          {target.explanation.map((e, i) => (
            <T key={i} variant="small" color={c.text}>• {e}</T>
          ))}
        </View>
      )}
    </Card>
  );
}

function Macro({ label, value }: { label: string; value: number | null }) {
  const c = useColors();
  return (
    <View style={{ minWidth: 70 }}>
      <T variant="small">{label}</T>
      <T variant="heading" color={c.text}>{value ?? '–'} g</T>
    </View>
  );
}
