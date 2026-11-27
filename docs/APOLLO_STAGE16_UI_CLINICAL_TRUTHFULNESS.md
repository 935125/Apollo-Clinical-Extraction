# APOLLO STAGE 16 — ANGULAR UI CLINICAL TRUTHFULNESS & PROVENANCE

## 1. Pre-Stage-16 UI Assertion Contradiction

Even when the backend validator assigned a non-active `assertionStatus`, two frontend bindings in [clinical-queue.html](file:///d:/AI%20Extraction/frontend/src/app/queue/clinical-queue.html) and [clinical-queue.ts](file:///d:/AI%20Extraction/frontend/src/app/queue/clinical-queue.ts) caused clinically unsafe display labels:

1. **Medication assertion binding (`clinical-queue.html`):** Previously evaluated `med.provenance?.clinicalContext?.assertion || med.assertionStatus`. Whenever `clinicalContext.assertion` held a stale regex value (e.g., `"current"`), a historical or discontinued medication could render as `"Current"`!
2. **Investigation order-intent helper (`clinical-queue.ts`):** `investigationOrderIntent(inv)` checked `inv.provenance?.clinicalContext?.assertion` *before* canonical `inv.assertionStatus`. On `"Order Serum Creatinine prior to Cycle 1 Day 1"`, the `\bprior\b` regex set `clinicalContext.assertion = "historical"`, causing the UI to display **`Historical`** for an active pre-chemotherapy lab order whose `inv.assertionStatus` was `"new_order"`!

---

## 2. Stage 16 Canonical-First Display Architecture

### 2.1 Authoritative Medication Assertion Helper (`medicationAssertionDisplay`)
Added in [clinical-queue.ts](file:///d:/AI%20Extraction/frontend/src/app/queue/clinical-queue.ts) and bound in [clinical-queue.html](file:///d:/AI%20Extraction/frontend/src/app/queue/clinical-queue.html):
- Evaluates canonical validated `med.assertionStatus` **first**:
  - `allergy` -> `Allergy`
  - `negated` -> `Negated`
  - `discontinued` -> `Discontinued`
  - `held` -> `Withheld`
  - `conditional` -> `Conditional`
  - `historical` -> `Historical` (`Completed course` sub-nuance permitted *only* when `clinicalContext.assertion === 'completed_course'` within the same `historical` bucket)
  - `current_medication` -> `Continued` / `Current medication`
  - `new_order` -> `New prescription`
  - `uncertain` -> `Requires verification`
- `provenance.clinicalContext.assertion` **cannot** promote or demote an entity across clinical buckets.

### 2.2 Authoritative Investigation Intent Helper (`investigationOrderIntent`)
Rewritten in [clinical-queue.ts](file:///d:/AI%20Extraction/frontend/src/app/queue/clinical-queue.ts):
- Evaluates canonical validated `inv.assertionStatus` **first**:
  - `negated` -> `Negated`
  - `conditional` -> `Conditional`
  - `historical` -> `Result documented` (when `resultValue` or `result_documented` exists) or `Historical`
  - `planned` -> `Planned`
  - `new_order` -> `Scheduled` / `Planned` (sub-nuance within future orders only) or `New order` — **never** `Historical`!

### 2.3 Minimal Partial-Quarantine Clinician Notice (`Partial · Verify against note`)
To preserve the clean Apollo Hospitals clinical aesthetic (green/ivory palette, single queue, `Show entries: 5 | 10`, zero intrusive dashboards or giant banners) while preventing partial extractions from looking deceptively complete:
- Added `hasPartialFactQuarantine` signal in [clinical-queue.ts](file:///d:/AI%20Extraction/frontend/src/app/queue/clinical-queue.ts#L171-L187), which triggers when `validationSummary.audit.partiallyAcceptedEntities > 0`, `removedAttributesCount > 0`, `rejectedEntitiesCount > 0`, or any entity carries `PARTIAL_FACT_QUARANTINED`.
- Renders a compact muted amber pill (`Partial · Verify against note`, `data-testid="partial-verification-pill"`) inline beside the AI model provenance badge (`✦ GPT-6.1 Sol · Microsoft Foundry` / `Local ONNX` / `Local ONNX · Fallback`) in [clinical-queue.html](file:///d:/AI%20Extraction/frontend/src/app/queue/clinical-queue.html#L390-L398) and [clinical-queue.scss](file:///d:/AI%20Extraction/frontend/src/app/queue/clinical-queue.scss).

---

## 3. Frontend Verification Evidence

- **Angular Unit Suite (`npx ng test --watch=false`):** `56/56` tests passed across `3/3` spec files (`app.spec.ts`, `emr.spec.ts`, `clinical-queue.spec.ts`), including the dedicated Stage 16 canonical-assertion override and `Partial · Verify against note` test.
- **Angular Production Build (`npm run build`):** Succeeded with `0` errors and `0` warnings.
- **Playwright Live Chromium Verification:** Verified against `http://localhost:4200/` in [stage16-clinical-truthfulness-e2e.mjs](file:///d:/AI%20Extraction/frontend/e2e/stage16-clinical-truthfulness-e2e.mjs), [model-provenance-e2e.mjs](file:///d:/AI%20Extraction/frontend/e2e/model-provenance-e2e.mjs), and [queue-page-size-e2e.mjs](file:///d:/AI%20Extraction/frontend/e2e/queue-page-size-e2e.mjs).
