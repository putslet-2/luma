export type SafetyStatus = 'Approved' | 'ReferralRecommended' | 'InsufficientData' | 'InvalidInput';
export type MealType = 'Breakfast' | 'Lunch' | 'Dinner' | 'Snack';
export type MeasurementSystem = 'Metric' | 'Imperial';

export const SAFETY_FLAGS = [
  'Pregnant',
  'Breastfeeding',
  'EatingDisorderHistory',
  'DiabetesOnGlucoseLoweringMedication',
  'ChronicKidneyDisease',
  'RecentBariatricSurgery',
  'OtherConditionRequiringIndividualCare',
] as const;
export type SafetyFlag = (typeof SAFETY_FLAGS)[number];

export const ACTIVITY_LEVELS = ['Sedentary', 'LightlyActive', 'ModeratelyActive', 'VeryActive', 'ExtraActive'] as const;
export const GOALS = ['LoseWeight', 'MaintainWeight', 'GainWeight', 'ImproveEatingHabits'] as const;
export const MACRO_PREFERENCES = ['Balanced', 'HigherProtein', 'LowerCarbohydrate', 'HigherCarbohydrate'] as const;
export const DIETARY_PATTERNS = ['Omnivore', 'Pescatarian', 'Vegetarian', 'Vegan'] as const;
export const MEAL_TYPES: MealType[] = ['Breakfast', 'Lunch', 'Dinner', 'Snack'];

export interface ConsentState {
  type: 'HealthDataProcessing' | 'AiCoach';
  granted: boolean;
}

export interface Target {
  targetId: string | null;
  safetyStatus: SafetyStatus;
  dailyCalories: number | null;
  minimumCaloriesInRange: number | null;
  maximumCaloriesInRange: number | null;
  proteinGrams: number | null;
  carbohydrateGrams: number | null;
  fatGrams: number | null;
  fibreGrams: number | null;
  estimatedBmrKcal: number | null;
  estimatedTdeeKcal: number | null;
  calculationMethod: string;
  calculationVersion: string;
  ruleSetVersion: string;
  ruleSetClinicallyReviewed: boolean;
  calculatedAt: string;
  explanation: string[];
  missingFields: string[];
  validationErrors: { field: string; code: string }[];
}

export interface Profile {
  dateOfBirth: string | null;
  measurementSystem: MeasurementSystem;
  heightCm: number | null;
  currentWeightKg: number | null;
  targetWeightKg: number | null;
  heightFeet: number | null;
  heightInches: number | null;
  currentWeightLb: number | null;
  targetWeightLb: number | null;
  physiologicalCalculationProfile: 'Male' | 'Female' | null;
  activityLevel: string | null;
  primaryGoal: string | null;
  macroPreference: string;
  dietaryPattern: string;
  dietaryPreferences: string[];
  allergies: string[];
  safetyQuestionnaireCompleted: boolean;
  safetyFlags: SafetyFlag[];
}

export interface ProfileUpdate {
  profile: Profile;
  target: Target;
}

export interface Totals {
  calories: number;
  proteinGrams: number;
  carbohydrateGrams: number;
  fatGrams: number;
  fibreGrams: number;
}

export interface MealItem {
  id: string;
  foodId: string | null;
  foodName: string;
  source: string;
  grams: number;
  calories: number;
  proteinGrams: number;
  carbohydrateGrams: number;
  fatGrams: number;
  fibreGrams: number;
  isUserCorrected: boolean;
}

export interface Meal {
  id: string;
  date: string;
  mealType: MealType;
  items: MealItem[];
  totals: Totals;
}

export interface DailyMeals {
  date: string;
  meals: Meal[];
  totals: Totals;
  markedComplete: boolean;
}

export interface WeekSummary {
  weekStart: string;
  weekEnd: string;
  weighIns: number;
  averageWeightKg: number | null;
  diaryDaysLogged: number;
  averageLoggedCalories: number | null;
  activityMinutes: number;
  isConsistent: boolean;
}

export interface Dashboard {
  date: string;
  target: Target | null;
  consumed: Totals;
  remainingCalories: number | null;
  withinFlexibleRange: boolean;
  progress: { nutrient: string; consumed: number; target: number | null; remaining: number | null; percent: number | null }[];
  meals: DailyMeals;
  weeklyProgress: { weeks: WeekSummary[]; trendKgPerWeek: number | null; consistentWeeks: number; explanation: string[] } | null;
}

export interface Food {
  id: string;
  name: string;
  brand: string | null;
  source: string;
  isVerifiedSource: boolean;
  servingSizeGrams: number | null;
  servingDescription: string | null;
  per100g: { energyKcal: number | null; protein: number | null; carbohydrate: number | null; fat: number | null; fibre: number | null };
}

export interface WeightEntry {
  id: string;
  date: string;
  weightKg: number;
  weightLb: number;
}

export interface WeeklyReview {
  id: string | null;
  status: 'InsufficientData' | 'NoChangeRecommended' | 'AdjustmentProposed' | 'GoalReviewSuggested' | 'NotAvailable';
  decision: string | null;
  periodStart: string;
  periodEnd: string;
  weeks: WeekSummary[];
  trendKgPerWeek: number | null;
  consistentWeeks: number;
  diaryCompleteness: number;
  dataIssues: string[];
  proposal: { deltaKcal: number; proposedTarget: { dailyCalories: number; minimumCaloriesInRange: number; maximumCaloriesInRange: number } } | null;
  requiresUserConfirmation: boolean;
  explanation: string[];
}

export interface CoachResponse {
  outcome: 'Answered' | 'Declined' | 'Unavailable';
  reply: string;
}
