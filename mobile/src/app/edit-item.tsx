import { useLocalSearchParams, useRouter } from 'expo-router';
import { useState } from 'react';

import { Button, Card, Check, ErrorText, Field, Row, Screen, T } from '@/components/ui';
import { api } from '@/lib/api';
import { useSession } from '@/lib/session';
import type { MealItem } from '@/lib/types';

export default function EditItem() {
  const { t } = useSession();
  const router = useRouter();
  const { item: raw } = useLocalSearchParams<{ item: string }>();
  const item = JSON.parse(raw ?? '{}') as MealItem;

  const [grams, setGrams] = useState(String(item.grams));
  const [correct, setCorrect] = useState(false);
  const [v, setV] = useState({
    calories: String(Math.round(item.calories)), protein: String(item.proteinGrams), carbs: String(item.carbohydrateGrams),
    fat: String(item.fatGrams), fibre: String(item.fibreGrams),
  });
  const [error, setError] = useState('');
  const n = (s: string) => Number(s.replace(',', '.')) || 0;
  const set = (k: keyof typeof v) => (s: string) => setV({ ...v, [k]: s });

  async function save() {
    try {
      await api.updateItem(item.id, correct
        ? { grams: n(grams), correctedValues: { calories: n(v.calories), proteinGrams: n(v.protein), carbohydrateGrams: n(v.carbs), fatGrams: n(v.fat), fibreGrams: n(v.fibre) } }
        : { grams: n(grams) });
      router.back();
    } catch {
      setError(t.genericError);
    }
  }

  async function remove() {
    try {
      await api.deleteItem(item.id);
      router.back();
    } catch {
      setError(t.genericError);
    }
  }

  return (
    <Screen>
      <T variant="heading">{item.foodName}</T>
      <T variant="small">{item.source}</T>
      <Card>
        <Field label={t.grams} keyboardType="decimal-pad" value={grams} onChangeText={setGrams} />
        <Check label={t.correctValues} checked={correct} onToggle={() => setCorrect(!correct)} />
        {correct ? (
          <>
            <Field label={`${t.calories} (kcal)`} keyboardType="decimal-pad" value={v.calories} onChangeText={set('calories')} />
            <Row>
              <Field label={`${t.protein} (g)`} keyboardType="decimal-pad" value={v.protein} onChangeText={set('protein')} />
              <Field label={`${t.carbohydrate} (g)`} keyboardType="decimal-pad" value={v.carbs} onChangeText={set('carbs')} />
            </Row>
            <Row>
              <Field label={`${t.fat} (g)`} keyboardType="decimal-pad" value={v.fat} onChangeText={set('fat')} />
              <Field label={`${t.fibre} (g)`} keyboardType="decimal-pad" value={v.fibre} onChangeText={set('fibre')} />
            </Row>
          </>
        ) : null}
      </Card>
      <ErrorText>{error}</ErrorText>
      <Button title={t.save} onPress={save} />
      <Button kind="ghost" title={t.remove} onPress={remove} />
    </Screen>
  );
}
