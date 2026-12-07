// Historical menu assertions replaced with the current API-only workspace export contract.
import { runSavedExportScenario } from './saved-export-harness.mjs';

await runSavedExportScenario(false, async ({ page, files, check }) => {
  const json = JSON.parse(files.json), auditJson = JSON.parse(files['audit-json']), fhir = JSON.parse(files.fhir);
  check('compact JSON is default versioned export with single source text', json.schemaVersion === 'apollo.clinical.compact.v1' && json.source.uhid === 'SYN-STAGE19-001' && typeof json.source.text === 'string' && json.source.offsetEncoding === 'UTF-16; zero-based; end-exclusive');
  check('full audit JSON is available separately with linked extractionId', auditJson.schemaVersion === 'apollo.clinical-extraction.export.v1' && auditJson.extraction.extractionId === json.auditRef.extractionId && json.auditRef.auditExportFormat === 'audit-json');
  check('compact JSON is substantially smaller than full audit JSON', files.json.length < files['audit-json'].length);
  const facts = ['medications', 'investigations', 'followUps', 'careAdvice', 'otherRecommendations'].flatMap(c => json[c]);
  check('JSON contains six saved facts', facts.length === 6);
  check('no invented route or monthly conversion', !('route' in json.medications[0]) && !('dose' in json.medications[0]) && json.medications[0].duration === 'one month');
  check('reviewed MRI is not new order or invented finding', json.investigations[0].orderIntent === 'report_reviewed' && !('result' in json.investigations[0]));
  check('conditional S1 remains conditional', json.otherRecommendations[0].condition === 'if leg pain persists' && json.otherRecommendations[0].procedureIntent === 'under_consideration');
  check('FHIR is a real collection Bundle', fhir.resourceType === 'Bundle' && fhir.type === 'collection');
  const resources = fhir.entry.map(e => e.resource);
  const fhirFacts = resources.flatMap(r => (r.extension || []).filter(e => e.url.endsWith('/extraction-entity')).map(e => JSON.parse(e.valueString)));
  check('FHIR fact IDs and assertions agree with compact JSON and reconstructed quotes', fhirFacts.length === facts.length && facts.every(e => fhirFacts.some(f => f.id === e.id && f.assertionStatus === e.assertionStatus && json.source.text.slice(e.evidence.start, e.evidence.end) === f.evidence.quote)));
  const doc = resources.find(r => r.resourceType === 'DocumentReference');
  const attached = JSON.parse(Buffer.from(doc.content[0].attachment.data, 'base64').toString('utf8'));
  check('FHIR canonical attachment retains all facts and limitations', attached.completeness.categoryCounts.careAdvice === 3 && attached.completeness.limitations.length > 0);
  check('FHIR has no executable/completed invented actions', resources.every(r => !['Procedure', 'Observation', 'ServiceRequest', 'MedicationRequest'].includes(r.resourceType)));
  const urls = new Set(fhir.entry.map(e => e.fullUrl));
  function references(value) { if (Array.isArray(value)) return value.flatMap(references); if (value && typeof value === 'object') return [...(value.reference ? [value.reference] : []), ...Object.values(value).flatMap(references)]; return []; }
  check('FHIR references resolve', references(fhir).every(r => urls.has(r)));
  check('CSV contains all six stable identities', facts.every(e => files.csv.includes(e.id)));
  check('downloads include closed accordion content', await page.locator('table').count() === 0 && files.csv.includes('Do not lift weights'));
});
