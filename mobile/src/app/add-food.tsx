import { useLocalSearchParams, useRouter } from 'expo-router';
import { useEffect, useState } from 'react';
import { ActivityIndicator, Pressable, View } from 'react-native';

import { Badge, Button, Card, ErrorText, Field, Row, Screen, T, useColors } from '@/components/ui';
import { api, today } from '@/lib/api';
import { fmt } from '@/lib/i18n';
import { useSession } from '@/lib/session';
import type { Food, MealType } from '@/lib/types';

export default function AddFood() {
  const { t } = useSession();
  const c = useColors();
  const router = useRouter();
  const params = useLocalSearchParams<{ meal?: string; date?: string }>();
  const meal = (params.meal ?? 'Snack') as MealType;
  const date = params.date ?? today();

  const [query, setQuery] = useState('');
  const [found, setFound] = useState<Food[] | null>(null);
  const [loading, setLoading] = useState(false);
  const [selected, setSelected] = useState<Food | null>(null);
  const [grams, setGrams] = useState('100');
  const [creating, setCreating] = useState(false);
  const [error, setError] = useState('');

  const searchable = query.trim().length >= 2;
  const results = searchable ? found : null;

  useEffect(() => {
    if (!searchable) return;
    const handle = setTimeout(async () => {
      setLoading(true);
      try {
        setFound(await api.searchFoods(query));
        setError('');
      } catch {
        setError(t.networkError);
      } finally {
        setLoading(false);
      }
    }, 400);
    return () => clearTimeout(handle);
  }, [query, searchable, t]);

  async function add(food: Food) {
    const g = Number(grams.replace(',', '.'));
    if (!g || g <= 0) return;
    try {
      await api.addMeal(date, meal, [{ foodId: food.id, grams: g }]);
      router.back();
    } catch {
      setError(t.genericError);
    }
  }

  if (creating) return <CreateFood onCreated={(f) => { setCreating(false); setSelected(f); }} onCancel={() => setCreating(false)} />;

  if (selected) {
    const g = Number(grams.replace(',', '.')) || 0;
    const v = (n: number | null) => Math.round(((n ?? 0) * g) / 10) / 10;
    return (
      <Screen>
        <T variant="heading">{selected.name}</T>
        <SourceBadge food={selected} />
        <Card>
          <Field label={t.grams} keyboardType="decimal-pad" value={grams} onChangeText={setGrams} />
          {selected.servingSizeGrams ? (
            <Button kind="secondary" title={`1 ${t.serving} (${selected.servingDescription ?? ''} ${selected.servingSizeGrams} g)`}
              onPress={() => setGrams(String(selected.servingSizeGrams))} />
          ) : null}
          <T variant="display" color={c.primary}>{Math.round(((selected.per100g.energyKcal ?? 0) * g) / 100)} <T variant="heading" color={c.muted}>kcal</T></T>
          <T variant="small">
            {t.protein} {v(selected.per100g.protein)} g · {t.carbohydrate} {v(selected.per100g.carbohydrate)} g · {t.fat} {v(selected.per100g.fat)} g · {t.fibre} {v(selected.per100g.fibre)} g
          </T>
        </Card>
        <ErrorText>{error}</ErrorText>
        <Button title={fmt(t.addToMeal, { meal: t[`Meal_${meal}`] })} onPress={() => add(selected)} />
        <Button kind="ghost" title={t.cancel} onPress={() => setSelected(null)} />
      </Screen>
    );
  }

  return (
    <Screen>
      <Field label={t[`Meal_${meal}`]} placeholder={t.searchFoods} value={query} onChangeText={setQuery} autoFocus returnKeyType="search" />
      <ErrorText>{error}</ErrorText>
      {loading ? <ActivityIndicator /> : null}
      {results?.length === 0 && !loading ? <T variant="small">{t.noResults}</T> : null}
      {results?.map((f) => (
        <Pressable key={f.id} onPress={() => { setSelected(f); setGrams(String(f.servingSizeGrams ?? 100)); }} accessibilityRole="button">
          <Card>
            <Row style={{ justifyContent: 'space-between' }}>
              <View style={{ flex: 1, gap: 4 }}>
                <T>{f.name}</T>
                {f.brand ? <T variant="small">{f.brand}</T> : null}
                <SourceBadge food={f} />
              </View>
              <T variant="small" color={c.text}>{f.per100g.energyKcal != null ? Math.round(f.per100g.energyKcal) : '–'} kcal {t.per100g}</T>
            </Row>
          </Card>
        </Pressable>
      ))}
      <Button kind="secondary" title={t.createFood} onPress={() => setCreating(true)} />
      <T variant="small" style={{ textAlign: 'center' }}>{t.dataSource}</T>
    </Screen>
  );
}

function SourceBadge({ food }: { food: Food }) {
  const { t } = useSession();
  return <Badge text={food.isVerifiedSource ? t.verified : t.yourFood} tone={food.isVerifiedSource ? 'primary' : 'accent'} />;
}

function CreateFood({ onCreated, onCancel }: { onCreated: (f: Food) => void; onCancel: () => void }) {
  const { t } = useSession();
  const [f, setF] = useState({ name: '', kcal: '', protein: '', carbs: '', fat: '', fibre: '' });
  const [error, setError] = useState('');
  const n = (s: string) => Number(s.replace(',', '.')) || 0;
  const set = (k: keyof typeof f) => (v: string) => setF({ ...f, [k]: v });

  async function save() {
    try {
      onCreated(await api.createFood({
        name: f.name, energyKcalPer100g: n(f.kcal), proteinPer100g: n(f.protein), carbohydratePer100g: n(f.carbs),
        fatPer100g: n(f.fat), fibrePer100g: n(f.fibre),
      }));
    } catch {
      setError(t.genericError);
    }
  }

  return (
    <Screen>
      <T variant="heading">{t.createFood}</T>
      <T variant="small">{t.userEnteredNote}</T>
      <Card>
        <Field label={t.foodName} value={f.name} onChangeText={set('name')} />
        <Field label={t.kcalPer100} keyboardType="decimal-pad" value={f.kcal} onChangeText={set('kcal')} />
        <Row>
          <Field label={t.proteinPer100} keyboardType="decimal-pad" value={f.protein} onChangeText={set('protein')} />
          <Field label={t.carbsPer100} keyboardType="decimal-pad" value={f.carbs} onChangeText={set('carbs')} />
        </Row>
        <Row>
          <Field label={t.fatPer100} keyboardType="decimal-pad" value={f.fat} onChangeText={set('fat')} />
          <Field label={t.fibrePer100} keyboardType="decimal-pad" value={f.fibre} onChangeText={set('fibre')} />
        </Row>
      </Card>
      <ErrorText>{error}</ErrorText>
      <Button title={t.saveFood} onPress={save} disabled={!f.name || !f.kcal} />
      <Button kind="ghost" title={t.cancel} onPress={onCancel} />
    </Screen>
  );
}
