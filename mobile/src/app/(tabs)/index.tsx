import { useFocusEffect, useRouter } from 'expo-router';
import { useCallback, useState } from 'react';
import { ActivityIndicator, Pressable, View } from 'react-native';

import { TargetSummary } from '@/components/target-summary';
import { Badge, Button, Card, Check, ErrorText, Progress, Row, Screen, T, useColors } from '@/components/ui';
import { api, today } from '@/lib/api';
import { useSession } from '@/lib/session';
import { MEAL_TYPES, type Dashboard } from '@/lib/types';

export default function Today() {
  const { t, language } = useSession();
  const c = useColors();
  const router = useRouter();
  const [date] = useState(today());
  const [data, setData] = useState<Dashboard | null>(null);
  const [error, setError] = useState('');

  const load = useCallback(async () => {
    try {
      setData(await api.dashboard(date));
      setError('');
    } catch {
      setError(t.networkError);
    }
  }, [date, t]);

  useFocusEffect(useCallback(() => { void load(); }, [load]));

  if (!data) {
    return <Screen>{error ? <ErrorText>{error}</ErrorText> : <ActivityIndicator style={{ marginTop: 48 }} />}</Screen>;
  }

  const target = data.target;
  const approved = target?.safetyStatus === 'Approved' && target.dailyCalories != null;
  // Round eaten first so "eaten" and "left" always add up to the target on screen.
  const remaining = (target?.dailyCalories ?? 0) - Math.round(data.consumed.calories);
  const progress = Object.fromEntries(data.progress.map((p) => [p.nutrient, p]));
  const dateLabel = new Date(`${date}T12:00:00`).toLocaleDateString(language, { weekday: 'long', day: 'numeric', month: 'long' });

  return (
    <Screen>
      <View style={{ gap: 2 }}>
        <T variant="small">{dateLabel}</T>
        <T variant="title">{t.tabToday}</T>
      </View>

      {approved && target ? (
        <Card>
          <T variant="display" color={c.primary}>{Math.round(Math.abs(remaining))}</T>
          <T color={c.muted}>{remaining >= 0 ? t.kcalLeft : t.kcalAbove}</T>
          <Row style={{ justifyContent: 'space-between', flexWrap: 'wrap' }}>
            <View><T variant="small">{t.target}</T><T variant="heading">{target.dailyCalories} kcal</T></View>
            <View><T variant="small">{t.range}</T><T variant="heading">{target.minimumCaloriesInRange}–{target.maximumCaloriesInRange}</T></View>
            <View><T variant="small">{t.eaten}</T><T variant="heading">{Math.round(data.consumed.calories)}</T></View>
          </Row>
          {data.withinFlexibleRange ? <Badge text={t.inRange} tone="primary" /> : null}
          <T variant="small">{t.rangeNote}</T>
          <View style={{ gap: 12 }}>
            <Progress label={t.protein} consumed={data.consumed.proteinGrams} target={progress.protein?.target ?? null} />
            <Progress label={t.carbohydrate} consumed={data.consumed.carbohydrateGrams} target={progress.carbohydrate?.target ?? null} />
            <Progress label={t.fat} consumed={data.consumed.fatGrams} target={progress.fat?.target ?? null} />
            <Progress label={t.fibre} consumed={data.consumed.fibreGrams} target={progress.fibre?.target ?? null} />
          </View>
        </Card>
      ) : target ? (
        <TargetSummary target={target} />
      ) : null}

      {MEAL_TYPES.map((type) => {
        const meal = data.meals.meals.find((m) => m.mealType === type);
        return (
          <Card key={type}>
            <Row style={{ justifyContent: 'space-between' }}>
              <View>
                <T variant="heading">{t[`Meal_${type}`]}</T>
                {meal ? <T variant="small">{Math.round(meal.totals.calories)} kcal</T> : null}
              </View>
              <Button kind="secondary" title={`+ ${t.addFood}`} onPress={() => router.push(`/add-food?meal=${type}&date=${date}`)} />
            </Row>
            {meal ? (
              meal.items.map((item) => (
                <Pressable key={item.id} accessibilityRole="button"
                  onPress={() => router.push({ pathname: '/edit-item', params: { item: JSON.stringify(item) } })}>
                  <Row style={{ justifyContent: 'space-between' }}>
                    <View style={{ flex: 1 }}>
                      <T>{item.foodName}</T>
                      <T variant="small">{Math.round(item.grams)} g{item.isUserCorrected ? ` · ${t.corrected}` : ''}</T>
                    </View>
                    <T variant="small" color={c.text}>{Math.round(item.calories)} kcal</T>
                  </Row>
                </Pressable>
              ))
            ) : (
              <T variant="small">{t.nothingLogged}</T>
            )}
          </Card>
        );
      })}

      <Check label={data.meals.markedComplete ? t.markedComplete : t.markComplete} checked={data.meals.markedComplete}
        onToggle={async () => { await api.setDayComplete(date, !data.meals.markedComplete); await load(); }} />

      {data.weeklyProgress ? (
        <Card tone="soft">
          <T variant="heading">{t.weeklyProgress}</T>
          {data.weeklyProgress.explanation.map((e, i) => <T key={i} variant="small" color={c.text}>{e}</T>)}
          <Button kind="ghost" title={`${t.tabProgress} →`} onPress={() => router.push('/progress')} />
        </Card>
      ) : null}
      <T variant="small" style={{ textAlign: 'center' }}>{t.dataSource}</T>
    </Screen>
  );
}
