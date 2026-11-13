# Luma 1.1, Phase 2 report: Luma Academy

Date: 2026-11-13. Scope: Phase 2 from [luma-1.1-plan.md](luma-1.1-plan.md). Nothing is committed.

## What was built

### Content
- **6 modules, 30 lessons**, each in English and Brazilian Portuguese:
  - **Energy basics:** what a calorie is, energy in and out, how your target is set, how weight loss works, why every number is an estimate.
  - **Nutrients:** protein, carbohydrates, fat, fibre, water and drinks.
  - **Building meals:** a balanced plate, portions without a scale, fresh vs processed vs ultra-processed, snacks, eating out.
  - **Tracking well:** logging without stress, reading a label, photo and AI estimates, missed days, how to weigh yourself.
  - **Everyday habits:** sleep, movement, hunger and fullness, stress and emotional eating, planning and shopping.
  - **Understanding progress:** why weight goes up and down, plateaus, progress beyond the scale, when Luma adjusts your target, keeping it off.
- Each lesson has a summary, 2–4 short paragraphs, key points and 2 quiz questions with 3 options and an explanation.
- The tone follows the rest of Luma: no "good/bad food" language, no shame, and estimates are called estimates.
- **Written by me and not reviewed.** Every lesson is `reviewed: false`, and the app shows "Not yet reviewed by a registered dietitian" on the Academy, every lesson and the "Why" sheet.
- Stored as JSON in `backend/src/Luma.Nutrition/Learning/Content/` and embedded in the build. The catalogue is validated when it loads: both languages present and the same length, unique ids, answers within the options, at most 5 questions.
- Correct answers are spread evenly (20 / 20 / 20 across the three positions), so "always pick B" doesn't work. A test keeps it that way.

### Backend
- `GET /api/learn/modules`: modules and lessons in the request language, with each person's progress, the overall count and the next unfinished lesson.
- `GET /api/learn/lessons/{id}`: the lesson, its questions **without answers or explanations**, the person's progress, and the previous and next lesson (across modules).
- `POST /api/learn/lessons/{id}/complete` with `{ "answers": [i, …] }`:
  - The quiz is scored on the server. The response has the score, and for every question whether it was right, the right option and the explanation.
  - Any score finishes the lesson, because the quiz is practice, not a test. Retries are allowed: the best and last scores and the number of attempts are kept, and the first finish date never changes.
  - Answers that don't fit the quiz (missing, wrong count, out of range) are rejected with 400 `quiz_answers_invalid`, and nothing is saved. An unknown lesson returns 404.
  - Two devices finishing at the same moment can't lose an attempt or overwrite a better score: the update is one SQL statement.
- **Access:** sign-in only. No health consent, profile or Premium is needed, so essential education is never behind the paywall.
- **Storage:** `learning.lesson_progress` (migration `AcademyLessonProgress`), unique per person and lesson. Only progress is stored; the content stays in code.
  - Included in the data export as `lessonProgress` and deleted with the account.
  - The first finish is audited (`academy.lesson_completed`).

### App
- **Learn tab → Luma Academy:**
  - Progress line and bar ("1 of 30 lessons finished").
  - A "Start here" / "Continue learning" card for the next unfinished lesson. When everything is done, it says so instead.
  - The six module cards, each with an icon, summary and "n of 5 done".
- **Module page:** lessons in order, with a check when finished, minutes and the best score.
- **Lesson page:**
  - Text, then key points, then the quiz.
  - Options are large, outlined tiles that screen readers announce as selectable.
  - "Check answers" asks for every answer first.
  - After checking: right and wrong answers are marked (with icons, not colour alone), with "Answer: …", the explanation, the score and the buttons Next lesson / Try again / Back to Academy.
  - A lesson without a quiz gets "Mark as finished" (all 30 currently have quizzes).
  - There's an error state with a retry button.
- **Home → "Why does this matter?"** now loads the Academy and lists the lessons on calories, protein, fibre and logging, with a check on finished ones. Each opens the full lesson.
- The Phase 1 local topics (`lib/l10n/learn_topics.dart`) are removed. Their content went into the Academy lessons.

## Fixed along the way
- **Uneven answer positions:** in the first draft, 39 of 60 answers were the middle option. Rebalanced, and the test now fails if more than half share a position.
- **Lost attempts under concurrency:** the integration test that finishes the same lesson 4 times at once got 2 attempts instead of 4. Fixed with an atomic update.
- **3× text overflow:** the "Correct / Not quite" row overflowed at the largest text size (caught by the large-text test) and now wraps.
- **Duplicate string key:** `tryAgain` already existed, so the copy I added was removed.

## Tests
| Suite | Result |
|---|---|
| Backend unit (`Luma.Nutrition.Tests`) | 1037 passed (21 new in `AcademyTests`) |
| Backend integration (`luma_test`) | 212 passed (16 new in `AcademyApiTests`) |
| App (`flutter test`) | 229 passed (was 217) |
| `flutter analyze` | no issues |

- **New unit tests:**
  - The catalogue has 6 modules and 30 lessons with unique ids.
  - Both languages are complete and the same length.
  - Answers are in range and spread evenly.
  - Every question has an explanation, and nothing is marked reviewed.
  - Validation rejects broken content.
  - Scoring: right, wrong, wrong count, out of range, and a lesson with no quiz.
- **New integration tests:**
  - The overview, and a Portuguese lesson.
  - Answers never appear in a lesson.
  - Neighbours across modules and at both ends; unknown lesson 404.
  - Server scoring with explanations, and the next lesson.
  - Any score finishes; retries keep the best score and the first date.
  - Invalid answers are rejected with nothing saved.
  - Progress is private to each person.
  - Sign-in is required, but consent and Premium aren't.
  - Concurrent finishes are counted once each.
  - Next lesson skips finished ones and is null when everything is done.
  - Export and account deletion.
- **New app tests** (`test/academy_test.dart`, with a fake Academy API in `test/academy_fixture.dart`):
  - The overview shows progress, where to start and every module.
  - No answers are shown before checking.
  - "Check answers" asks for every answer and only then POSTs `{answers: [0, 2]}`. Each answer is then explained.
  - Try again clears the answers; Next lesson opens the following one.
  - The quiz-less "Mark as finished" path.
  - Finished lessons show a check and the best score.
  - The all-done message.
  - Offline error and retry.
  - Results fit at 3× text.
  - The Academy, a module and a lesson were added to the large-text and high-contrast checks.
  - The Home "Why" test now opens an Academy lesson.

## UI check (browser at phone size, 375 × 812)
I used a profile web build against the local API. The API was restarted once to apply the migration. I signed in with a throwaway local account, which was deleted afterwards (204, then 401).
- **Home → "Why does this matter?":** the sheet listed the four lessons with summaries, minutes and the "not reviewed" note.
- **"What is a calorie?":** module and minutes, text, key points, then the quiz.
- **Quiz:** I answered one right and one wrong. "Correct" showed with the explanation; the wrong one was marked, with "Answer: Being roughly right most days" and its explanation; the score said "1 of 2 correct", followed by the three buttons.
- **Learn tab:** "1 of 30 lessons finished", "Continue learning: Energy in, energy out", and the module cards with "1 of 5 done".
- **Energy basics module:** a check on lesson 1, "Best: 1 of 2", and numbers on the others.
- The export showed 1 progress row before the account was deleted.

**Not checked in the browser:** the Portuguese text on screen (covered by the API test and the content completeness tests), and a real phone.

## Left over / for later
- **Dietitian review:** all 30 lessons need a registered dietitian's review before launch. Set `reviewed: true` per lesson after review, and the note disappears for that lesson.
- **"Back to Academy" from Home:** when a lesson is opened from the Home "Why" sheet, this button returns to Home. The label could change to "Done" in that case. This is a small wording issue, not a bug.
- **Lesson links elsewhere:** only Home's "Why" sheet links into lessons today. Natural next places are the weekly report (Phase 3) and the progress chart ("Why your weight goes up and down").
- **APKs:** the APKs on the Desktop are older builds. Rebuild them to try the Academy on the phone.
- Phases 3–4 have not started.
