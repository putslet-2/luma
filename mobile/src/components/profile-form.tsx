import { useState } from 'react';
import { View } from 'react-native';

import { api, ApiError } from '@/lib/api';
import { useSession } from '@/lib/session';
import {
  ACTIVITY_LEVELS, DIETARY_PATTERNS, GOALS, MACRO_PREFERENCES, SAFETY_FLAGS,
  type MeasurementSystem, type Profile, type SafetyFlag, type Target,
} from '@/lib/types';

import { Button, Card, Check, Choice, ErrorText, Field, Row, T } from './ui';

const num = (s: string): number | undefined => {
  const n = Number(s.replace(',', '.'));
  return s.trim() === '' || Number.isNaN(n) ? undefined : n;
};
const str = (n: number | null | undefined) => (n == null ? '' : String(n));

export function ProfileForm({ initial, onSaved }: { initial?: Profile | null; onSaved: (target: Target) => void }) {
  const { t } = useSession();
  const [system, setSystem] = useState<MeasurementSystem>(initial?.measurementSystem ?? 'Metric');
  const [dob, setDob] = useState(initial?.dateOfBirth ?? '');
  const [heightCm, setHeightCm] = useState(str(initial?.heightCm));
  const [feet, setFeet] = useState(str(initial?.heightFeet));
  const [inches, setInches] = useState(str(initial?.heightInches));
  const [weight, setWeight] = useState(str(system === 'Metric' ? initial?.currentWeightKg : initial?.currentWeightLb));
  const [targetWeight, setTargetWeight] = useState(str(system === 'Metric' ? initial?.targetWeightKg : initial?.targetWeightLb));
  const [calcProfile, setCalcProfile] = useState<'Male' | 'Female' | 'None'>(initial?.physiologicalCalculationProfile ?? 'None');
  const [activity, setActivity] = useState<string | null>(initial?.activityLevel ?? null);
  const [goal, setGoal] = useState<string | null>(initial?.primaryGoal ?? null);
  const [macro, setMacro] = useState(initial?.macroPreference ?? 'Balanced');
  const [diet, setDiet] = useState(initial?.dietaryPattern ?? 'Omnivore');
  const [allergies, setAllergies] = useState((initial?.allergies ?? []).join(', '));
  const [prefs, setPrefs] = useState((initial?.dietaryPreferences ?? []).join(', '));
  const [flags, setFlags] = useState<SafetyFlag[]>(initial?.safetyFlags ?? []);
  const [noneApply, setNoneApply] = useState(!!initial?.safetyQuestionnaireCompleted && (initial?.safetyFlags.length ?? 0) === 0);
  const [error, setError] = useState('');
  const [saving, setSaving] = useState(false);

  const answered = noneApply || flags.length > 0;
  const toggleFlag = (f: SafetyFlag) => {
    setNoneApply(false);
    setFlags((cur) => (cur.includes(f) ? cur.filter((x) => x !== f) : [...cur, f]));
  };
  const list = (s: string) => s.split(',').map((x) => x.trim()).filter(Boolean);

  async function save() {
    if (!answered) {
      setError(t.answerSafety);
      return;
    }
    setSaving(true);
    setError('');
    const measurements =
      system === 'Metric'
        ? { system, heightCm: num(heightCm), weightKg: num(weight), targetWeightKg: num(targetWeight) }
        : { system, heightFeet: num(feet), heightInches: num(inches), weightLb: num(weight), targetWeightLb: num(targetWeight) };
    try {
      const res = await api.saveProfile({
        dateOfBirth: /^\d{4}-\d{2}-\d{2}$/.test(dob) ? dob : null,
        measurements,
        physiologicalCalculationProfile: calcProfile === 'None' ? null : calcProfile,
        activityLevel: activity,
        primaryGoal: goal,
        macroPreference: macro,
        dietaryPattern: diet,
        dietaryPreferences: list(prefs),
        allergies: list(allergies),
        safetyQuestionnaireCompleted: true,
        safetyFlags: noneApply ? [] : flags,
      });
      onSaved(res.target);
    } catch (e) {
      setError(e instanceof ApiError ? t.genericError : t.networkError);
    } finally {
      setSaving(false);
    }
  }

  return (
    <View style={{ gap: 16 }}>
      <Card>
        <T variant="heading">{t.aboutYou}</T>
        <Choice label={t.units} value={system} onChange={setSystem}
          options={[{ value: 'Metric', label: t.metric }, { value: 'Imperial', label: t.imperial }]} />
        <Field label={t.dateOfBirth} placeholder={t.dateFormat} value={dob} onChangeText={setDob} autoComplete="birthdate-full" />
        {system === 'Metric' ? (
          <Field label={`${t.height} (cm)`} keyboardType="decimal-pad" value={heightCm} onChangeText={setHeightCm} />
        ) : (
          <Row>
            <Field label={`${t.height} (${t.feet})`} keyboardType="number-pad" value={feet} onChangeText={setFeet} />
            <Field label={t.inches} keyboardType="decimal-pad" value={inches} onChangeText={setInches} />
          </Row>
        )}
        <Row>
          <Field label={`${t.currentWeight} (${system === 'Metric' ? 'kg' : 'lb'})`} keyboardType="decimal-pad" value={weight} onChangeText={setWeight} />
          <Field label={t.targetWeight} keyboardType="decimal-pad" value={targetWeight} onChangeText={setTargetWeight} />
        </Row>
        <Choice label={t.calcProfile} help={t.calcProfileHelp} value={calcProfile} onChange={setCalcProfile}
          options={[{ value: 'Female', label: t.female }, { value: 'Male', label: t.male }, { value: 'None', label: t.preferNotToSay }]} />
      </Card>

      <Card>
        <Choice label={t.activityLevel} value={activity} onChange={setActivity}
          options={ACTIVITY_LEVELS.map((a) => ({ value: a, label: t[`ActivityLevel_${a}`] }))} />
        <Choice label={t.goal} value={goal} onChange={setGoal} options={GOALS.map((g) => ({ value: g, label: t[`Goal_${g}`] }))} />
      </Card>

      <Card>
        <Choice label={t.eatingStyle} value={diet} onChange={setDiet} options={DIETARY_PATTERNS.map((d) => ({ value: d, label: t[`Diet_${d}`] }))} />
        <Choice label={t.macroStyle} value={macro} onChange={setMacro} options={MACRO_PREFERENCES.map((m) => ({ value: m, label: t[`Macro_${m}`] }))} />
        <Field label={t.allergies} value={allergies} onChangeText={setAllergies} placeholder="peanut, gluten" />
        <Field label={t.preferences} value={prefs} onChangeText={setPrefs} placeholder="halal, lactose_free" />
      </Card>

      <Card>
        <T variant="heading">{t.safetyTitle}</T>
        <T variant="small">{t.safetyHelp}</T>
        {SAFETY_FLAGS.map((f) => (
          <Check key={f} label={t[`Flag_${f}`]} checked={flags.includes(f)} onToggle={() => toggleFlag(f)} />
        ))}
        <Check label={t.noneApply} checked={noneApply} onToggle={() => { setNoneApply(!noneApply); setFlags([]); }} />
      </Card>

      <ErrorText>{error}</ErrorText>
      <Button title={saving ? t.saving : t.saveProfile} onPress={save} loading={saving} />
    </View>
  );
}
