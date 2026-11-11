import { useFocusEffect } from 'expo-router';
import { useCallback, useState } from 'react';
import { View } from 'react-native';

import { Badge, Button, Card, Choice, ErrorText, Field, Row, Screen, T, useColors } from '@/components/ui';
import { api, ApiError, today } from '@/lib/api';
import { fmt } from '@/lib/i18n';
import { useSession } from '@/lib/session';
import type { MeasurementSystem, WeeklyReview, WeightEntry } from '@/lib/types';

const SCALE = [1, 2, 3, 4, 5].map((n) => ({ value: String(n), label: String(n) }));

export default function ProgressScreen() {
  const { t, language } = useSession();
  const c = useColors();
  const [unit, setUnit] = useState<MeasurementSystem>('Metric');
  const [weights, setWeights] = useState<WeightEntry[]>([]);
  const [review, setReview] = useState<WeeklyReview | null>(null);
  const [weight, setWeight] = useState('');
  const [message, setMessage] = useState('');
  const [error, setError] = useState('');
  const [wb, setWb] = useState({ energy: '3', hunger: '3', mood: '3' });
  const [act, setAct] = useState({ type: '', minutes: '' });

  const load = useCallback(async () => {
    try {
      const [w, r, p] = await Promise.all([api.weights(), api.weeklyReview().catch(() => null), api.profile()]);
      setWeights(w);
      setReview(r);
      setUnit(p.measurementSystem);
    } catch {
      setError(t.networkError);
    }
  }, [t]);

  useFocusEffect(useCallback(() => { void load(); }, [load]));

  const show = (w: WeightEntry) => (unit === 'Metric' ? `${w.weightKg.toFixed(1)} kg` : `${w.weightLb.toFixed(1)} lb`);
  const showKg = (kg: number) => (unit === 'Metric' ? `${kg.toFixed(1)} kg` : `${(kg / 0.45359237).toFixed(1)} lb`);

  async function addWeight() {
    const n = Number(weight.replace(',', '.'));
    if (!n) return;
    try {
      await api.addWeight(today(), n, unit);
      setWeight('');
      await load();
    } catch {
      setError(t.genericError);
    }
  }

  async function decide(accept: boolean) {
    if (!review?.id) return;
    try {
      if (accept) {
        await api.acceptReview(review.id);
        setMessage(t.changeApplied);
      } else {
        await api.rejectReview(review.id);
      }
      await load();
    } catch (e) {
      setError(e instanceof ApiError && e.status === 409 ? t.genericError : t.networkError);
    }
  }

  const weeks = review?.weeks ?? [];
  const avgs = weeks.map((w) => w.averageWeightKg).filter((x): x is number => x != null);
  const min = Math.min(...avgs) - 0.5;
  const max = Math.max(...avgs) + 0.5;

  return (
    <Screen>
      <T variant="title">{t.tabProgress}</T>

      <Card>
        <T variant="heading">{t.logWeight}</T>
        <Row>
          <Field label={`${t.weight} (${unit === 'Metric' ? 'kg' : 'lb'})`} keyboardType="decimal-pad" value={weight} onChangeText={setWeight} />
          <Button title={t.add} onPress={addWeight} style={{ alignSelf: 'flex-end' }} />
        </Row>
        <T variant="small">{t.trendNote}</T>
      </Card>

      {review ? (
        <Card>
          <T variant="heading">{t.review}</T>
          {weeks.length > 0 ? (
            <Row style={{ alignItems: 'flex-end', height: 120 }}>
              {weeks.map((w) => (
                <View key={w.weekStart} style={{ flex: 1, alignItems: 'center', gap: 4 }}>
                  <T variant="small">{w.averageWeightKg != null ? showKg(w.averageWeightKg) : '–'}</T>
                  <View style={{
                    width: '70%', borderRadius: 6, backgroundColor: w.isConsistent ? c.primary : c.track,
                    height: w.averageWeightKg != null && max > min ? 16 + ((w.averageWeightKg - min) / (max - min)) * 60 : 8,
                  }} />
                  <T variant="small">{new Date(`${w.weekStart}T12:00:00`).toLocaleDateString(language, { day: 'numeric', month: 'short' })}</T>
                </View>
              ))}
            </Row>
          ) : null}
          {review.explanation.map((e, i) => <T key={i} variant="small" color={c.text}>• {e}</T>)}
          {review.proposal && review.requiresUserConfirmation ? (
            <View style={{ gap: 8 }}>
              <Badge tone="accent" text={`${review.proposal.proposedTarget.dailyCalories} kcal (${review.proposal.deltaKcal > 0 ? '+' : ''}${review.proposal.deltaKcal})`} />
              <Button title={t.acceptChange} onPress={() => decide(true)} />
              <Button kind="secondary" title={t.keepCurrent} onPress={() => decide(false)} />
            </View>
          ) : null}
          {message ? <T color={c.primary}>{message}</T> : null}
        </Card>
      ) : null}

      <Card>
        <T variant="heading">{t.checkIn}</T>
        <Choice label={t.energy} options={SCALE} value={wb.energy} onChange={(v) => setWb({ ...wb, energy: v })} />
        <Choice label={t.hunger} options={SCALE} value={wb.hunger} onChange={(v) => setWb({ ...wb, hunger: v })} />
        <Choice label={t.mood} options={SCALE} value={wb.mood} onChange={(v) => setWb({ ...wb, mood: v })} />
        <Button kind="secondary" title={t.saveCheckIn} onPress={async () => {
          await api.addWellbeing(today(), Number(wb.energy), Number(wb.hunger), Number(wb.mood));
          setMessage(t.saved);
        }} />
      </Card>

      <Card>
        <T variant="heading">{t.activity}</T>
        <Row>
          <Field label={t.activityType} value={act.type} onChangeText={(v) => setAct({ ...act, type: v })} />
          <Field label={t.minutes} keyboardType="number-pad" value={act.minutes} onChangeText={(v) => setAct({ ...act, minutes: v })} />
        </Row>
        <Button kind="secondary" title={t.add} disabled={!act.type || !Number(act.minutes)} onPress={async () => {
          await api.addActivity(today(), act.type, Number(act.minutes));
          setAct({ type: '', minutes: '' });
          setMessage(t.saved);
        }} />
      </Card>

      <Card>
        <T variant="heading">{t.recentWeighIns}</T>
        {[...weights].reverse().slice(0, 10).map((w) => (
          <Row key={w.id} style={{ justifyContent: 'space-between' }}>
            <T>{new Date(`${w.date}T12:00:00`).toLocaleDateString(language)}</T>
            <T>{show(w)}</T>
          </Row>
        ))}
        {weights.length === 0 ? <T variant="small">{fmt(t.noWeighIns, {})}</T> : null}
      </Card>
      <ErrorText>{error}</ErrorText>
    </Screen>
  );
}
