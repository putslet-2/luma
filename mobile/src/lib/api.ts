import type {
  CoachResponse, ConsentState, Dashboard, DailyMeals, Food, MealItem, Profile, ProfileUpdate, Target,
  WeeklyReview, WeightEntry,
} from './types';

// The app only talks to the Luma backend. No AI or food-database keys ever live in the app.
export const API_URL = process.env.EXPO_PUBLIC_API_URL ?? 'http://localhost:5299';

export class ApiError extends Error {
  constructor(public status: number, public code: string) {
    super(code);
  }
}

let token: string | null = null;
let language = 'en';
let onUnauthorized: (() => void) | null = null;

export function configureApi(opts: { token?: string | null; language?: string; onUnauthorized?: () => void }) {
  if (opts.token !== undefined) token = opts.token;
  if (opts.language !== undefined) language = opts.language;
  if (opts.onUnauthorized !== undefined) onUnauthorized = opts.onUnauthorized;
}

async function request<T>(method: string, path: string, body?: unknown): Promise<T> {
  const res = await fetch(`${API_URL}${path}`, {
    method,
    headers: {
      Accept: 'application/json',
      'Accept-Language': language,
      ...(body !== undefined ? { 'Content-Type': 'application/json' } : {}),
      ...(token ? { Authorization: `Bearer ${token}` } : {}),
    },
    body: body !== undefined ? JSON.stringify(body) : undefined,
  });
  if (res.status === 401 && token) onUnauthorized?.();
  if (!res.ok) {
    let code = `http_${res.status}`;
    try {
      const problem = await res.json();
      code = problem.code ?? problem.title ?? code;
    } catch {
      // not JSON
    }
    throw new ApiError(res.status, code);
  }
  if (res.status === 204) return undefined as T;
  return (await res.json()) as T;
}

const get = <T,>(p: string) => request<T>('GET', p);
const post = <T,>(p: string, b?: unknown) => request<T>('POST', p, b);

export const api = {
  register: (email: string, password: string, preferredLanguage: string) =>
    post<{ accessToken: string }>('/api/auth/register', { email, password, preferredLanguage }),
  login: (email: string, password: string) => post<{ accessToken: string }>('/api/auth/login', { email, password }),

  consents: () => get<ConsentState[]>('/api/consents'),
  setConsent: (type: ConsentState['type'], granted: boolean) => post<void>('/api/consents', { type, granted }),

  profile: () => get<Profile>('/api/profile'),
  saveProfile: (body: unknown) => request<ProfileUpdate>('PUT', '/api/profile', body),

  currentTarget: () => get<Target>('/api/nutrition/targets/current'),
  dashboard: (date: string) => get<Dashboard>(`/api/dashboard?date=${date}`),

  searchFoods: (q: string) => get<Food[]>(`/api/foods/search?q=${encodeURIComponent(q)}`),
  createFood: (body: unknown) => post<Food>('/api/foods', body),
  addMeal: (date: string, mealType: string, items: { foodId: string; grams: number }[]) =>
    post<unknown>('/api/meals', { date, mealType, items }),
  dailyMeals: (date: string) => get<DailyMeals>(`/api/meals/daily?date=${date}`),
  updateItem: (id: string, body: unknown) => request<MealItem>('PATCH', `/api/meals/items/${id}`, body),
  deleteItem: (id: string) => request<void>('DELETE', `/api/meals/items/${id}`),
  setDayComplete: (date: string, complete: boolean) => request<void>('PUT', `/api/meals/days/${date}/complete?complete=${complete}`),

  weights: () => get<WeightEntry[]>('/api/weight-entries'),
  addWeight: (date: string, weight: number, unit: 'Metric' | 'Imperial') => post<WeightEntry>('/api/weight-entries', { date, weight, unit }),
  deleteWeight: (id: string) => request<void>('DELETE', `/api/weight-entries/${id}`),
  addActivity: (date: string, activityType: string, minutes: number) => post<void>('/api/activity-entries', { date, activityType, minutes }),
  addWellbeing: (date: string, energy: number, hunger: number, mood: number) =>
    post<void>('/api/wellbeing-entries', { date, energy, hunger, mood }),

  weeklyReview: () => get<WeeklyReview>('/api/nutrition/weekly-review'),
  acceptReview: (id: string) => post<Target>(`/api/nutrition/weekly-review/${id}/accept`),
  rejectReview: (id: string) => post<void>(`/api/nutrition/weekly-review/${id}/reject`),

  coach: (messages: { fromUser: boolean; text: string }[], date: string) =>
    post<CoachResponse>('/api/coach/messages', { messages, date }),

  exportData: () => get<unknown>('/api/me/export'),
  deleteAccount: () => request<void>('DELETE', '/api/me'),
};

export function today(offsetDays = 0): string {
  const d = new Date();
  d.setDate(d.getDate() + offsetDays);
  const m = `${d.getMonth() + 1}`.padStart(2, '0');
  const day = `${d.getDate()}`.padStart(2, '0');
  return `${d.getFullYear()}-${m}-${day}`;
}
