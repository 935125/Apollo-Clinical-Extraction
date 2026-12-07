// ============================================================================
// FhirR4Mapper.cs — HL7 FHIR R4 Interoperability Bundle Mapper
//
// Maps extracted clinical entities and structured medications into HL7 FHIR R4
// collection Bundles for the /api/v1/extractions/{id}/fhir and /api/v1/fhir/export
// endpoints. Supports three profiles: generic Condition/MedicationStatement/Observation
// bundles, MedicationRequest/DiagnosticReport bundles (for both legacy NER and modern
// extraction responses), and the clinical-semantic interoperability profile (with
// DocumentReference, Provenance, ServiceRequest, MedicationAdministration, and draft
// proposal guards to avoid auto-promoting unapproved extractions to active orders).
// ============================================================================
using Apollo.Backend.Models;

namespace Apollo.Backend.Fhir;

public class FhirR4Mapper
{
    // Maps legacy NER entities and structured medications into a FHIR R4 Condition,
    // MedicationStatement, and Observation collection Bundle (skipping negated entities).
    public static Dictionary<string, object?> ToFhirBundle(
        string noteText,
        IReadOnlyList<ClinicalEntityResponse> entities,
        IReadOnlyList<StructuredMedicationResponse> structuredMeds,
        string? patientId = null)
    {
        string subjectRef = !string.IsNullOrWhiteSpace(patientId) ? $"Patient/{patientId}" : "urn:uuid:patient-subject";
        var entries = new List<Dictionary<string, object?>>();

        // 1. Conditions
        foreach (var e in entities)
        {
            if (e.Category.Equals("CONDITION", StringComparison.OrdinalIgnoreCase) ||
                e.Category.Equals("DISEASE", StringComparison.OrdinalIgnoreCase))
            {
                if (e.Certainty != null && e.Certainty.Equals("Negated", StringComparison.OrdinalIgnoreCase))
                    continue;

                string clinicalStatus = (e.Temporality != null && e.Temporality.Equals("Historical", StringComparison.OrdinalIgnoreCase))
                    ? "resolved"
                    : "active";

                string verificationStatus = (e.Certainty != null && e.Certainty.Equals("Possible", StringComparison.OrdinalIgnoreCase))
                    ? "differential"
                    : "confirmed";

                string condId = $"cond-{Guid.NewGuid():N}";
                var condResource = new Dictionary<string, object?>
                {
                    ["resourceType"] = "Condition",
                    ["id"] = condId,
                    ["clinicalStatus"] = new Dictionary<string, object?>
                    {
                        ["coding"] = new[]
                        {
                            new Dictionary<string, object?>
                            {
                                ["system"] = "http://terminology.hl7.org/CodeSystem/condition-clinical",
                                ["code"] = clinicalStatus
                            }
                        }
                    },
                    ["verificationStatus"] = new Dictionary<string, object?>
                    {
                        ["coding"] = new[]
                        {
                            new Dictionary<string, object?>
                            {
                                ["system"] = "http://terminology.hl7.org/CodeSystem/condition-ver-status",
                                ["code"] = verificationStatus
                            }
                        }
                    },
                    ["code"] = new Dictionary<string, object?>
                    {
                        ["text"] = e.Text,
                        ["coding"] = e.ConceptCode != null ? new[]
                        {
                            new Dictionary<string, object?>
                            {
                                ["system"] = e.ConceptCode.StartsWith("SNOMED:") ? "http://snomed.info/sct" : "http://hl7.org/fhir/sid/icd-10",
                                ["code"] = e.ConceptCode.Split(':').Last(),
                                ["display"] = e.CanonicalName ?? e.Text
                            }
                        } : Array.Empty<Dictionary<string, object?>>()
                    },
                    ["subject"] = new Dictionary<string, object?> { ["reference"] = subjectRef }
                };

                entries.Add(new Dictionary<string, object?>
                {
                    ["fullUrl"] = $"urn:uuid:{condId}",
                    ["resource"] = condResource
                });
            }
        }

        // 2. Medication Statements
        if (structuredMeds.Count > 0)
        {
            foreach (var sm in structuredMeds)
            {
                if (sm.Certainty != null && sm.Certainty.Equals("Negated", StringComparison.OrdinalIgnoreCase))
                    continue;

                string medStatus = (sm.Certainty != null && sm.Certainty.Equals("Historical", StringComparison.OrdinalIgnoreCase))
                    ? "stopped"
                    : "active";

                string medId = $"med-{Guid.NewGuid():N}";
                string doseStr = sm.Dose ?? sm.Dosage ?? "";
                string dosageText = $"{doseStr} {sm.Route} {sm.Frequency} {sm.Duration}".Trim();

                var medResource = new Dictionary<string, object?>
                {
                    ["resourceType"] = "MedicationStatement",
                    ["id"] = medId,
                    ["status"] = medStatus,
                    ["medicationCodeableConcept"] = new Dictionary<string, object?>
                    {
                        ["text"] = sm.Drug,
                        ["coding"] = sm.ConceptCode != null ? new[]
                        {
                            new Dictionary<string, object?>
                            {
                                ["system"] = "http://www.nlm.nih.gov/research/umls/rxnorm",
                                ["code"] = sm.ConceptCode.Replace("RxNorm:", ""),
                                ["display"] = sm.Drug
                            }
                        } : Array.Empty<Dictionary<string, object?>>()
                    },
                    ["dosage"] = new[]
                    {
                        new Dictionary<string, object?>
                        {
                            ["text"] = dosageText,
                            ["route"] = sm.Route != null ? new Dictionary<string, object?> { ["text"] = sm.Route } : null
                        }
                    },
                    ["subject"] = new Dictionary<string, object?> { ["reference"] = subjectRef }
                };

                entries.Add(new Dictionary<string, object?>
                {
                    ["fullUrl"] = $"urn:uuid:{medId}",
                    ["resource"] = medResource
                });
            }
        }
        else
        {
            foreach (var e in entities)
            {
                if (e.Category.Equals("MEDICATION", StringComparison.OrdinalIgnoreCase) &&
                    !(e.Certainty != null && e.Certainty.Equals("Negated", StringComparison.OrdinalIgnoreCase)))
                {
                    string medId = $"med-{Guid.NewGuid():N}";
                    var medResource = new Dictionary<string, object?>
                    {
                        ["resourceType"] = "MedicationStatement",
                        ["id"] = medId,
                        ["status"] = "active",
                        ["medicationCodeableConcept"] = new Dictionary<string, object?>
                        {
                            ["text"] = e.Text,
                            ["coding"] = e.ConceptCode != null ? new[]
                            {
                                new Dictionary<string, object?>
                                {
                                    ["system"] = "http://www.nlm.nih.gov/research/umls/rxnorm",
                                    ["code"] = e.ConceptCode.Replace("RxNorm:", ""),
                                    ["display"] = e.CanonicalName ?? e.Text
                                }
                            } : Array.Empty<Dictionary<string, object?>>()
                        },
                        ["subject"] = new Dictionary<string, object?> { ["reference"] = subjectRef }
                    };

                    entries.Add(new Dictionary<string, object?>
                    {
                        ["fullUrl"] = $"urn:uuid:{medId}",
                        ["resource"] = medResource
                    });
                }
            }
        }

        // 3. Observations (Labs & Investigations)
        foreach (var e in entities)
        {
            bool isLab = e.Category.Equals("LAB", StringComparison.OrdinalIgnoreCase) ||
                         e.Category.Equals("LAB_TEST", StringComparison.OrdinalIgnoreCase) ||
                         e.Category.Equals("INVESTIGATION", StringComparison.OrdinalIgnoreCase) ||
                         (e.ConceptCode != null && e.ConceptCode.StartsWith("LOINC:"));

            if (isLab && !(e.Certainty != null && e.Certainty.Equals("Negated", StringComparison.OrdinalIgnoreCase)))
            {
                string status = "preliminary";
                string loincCode = e.ConceptCode != null && e.ConceptCode.StartsWith("LOINC:") ?
                    e.ConceptCode.Replace("LOINC:", "") : "unknown";

                string obsId = $"obs-{Guid.NewGuid():N}";
                var obsResource = new Dictionary<string, object?>
                {
                    ["resourceType"] = "Observation",
                    ["id"] = obsId,
                    ["status"] = status,
                    ["category"] = new[]
                    {
                        new Dictionary<string, object?>
                        {
                            ["coding"] = new[]
                            {
                                new Dictionary<string, object?>
                                {
                                    ["system"] = "http://terminology.hl7.org/CodeSystem/observation-category",
                                    ["code"] = "laboratory"
                                }
                            }
                        }
                    },
                    ["code"] = new Dictionary<string, object?>
                    {
                        ["text"] = e.Text,
                        ["coding"] = loincCode != "unknown" ? new[]
                        {
                            new Dictionary<string, object?>
                            {
                                ["system"] = "http://loinc.org",
                                ["code"] = loincCode,
                                ["display"] = e.CanonicalName ?? e.Text
                            }
                        } : Array.Empty<Dictionary<string, object?>>()
                    },
                    ["subject"] = new Dictionary<string, object?> { ["reference"] = subjectRef }
                };

                entries.Add(new Dictionary<string, object?>
                {
                    ["fullUrl"] = $"urn:uuid:{obsId}",
                    ["resource"] = obsResource
                });
            }
        }

        return new Dictionary<string, object?>
        {
            ["resourceType"] = "Bundle",
            ["type"] = "collection",
            ["id"] = $"bundle-{Guid.NewGuid():N}",
            ["timestamp"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:sszzz"),
            ["entry"] = entries
        };
    }

    // Maps a legacy ClinicalNERResponse into a FHIR R4 Bundle of MedicationRequest and DiagnosticReport resources.
    public static Dictionary<string, object?> ToMedicationRequestAndDiagnosticReportBundle(
        ClinicalNERResponse nerResponse,
        string? patientId = null)
    {
        string subjectRef = !string.IsNullOrWhiteSpace(patientId) ? $"Patient/{patientId}" : "urn:uuid:patient-subject";
        var entries = new List<Dictionary<string, object?>>();

        // 1. MedicationRequest resources from StructuredMedications (or MEDICATION entities)
        if (nerResponse.StructuredMedications != null && nerResponse.StructuredMedications.Count > 0)
        {
            foreach (var sm in nerResponse.StructuredMedications)
            {
                if (sm.Certainty != null && sm.Certainty.Equals("Negated", StringComparison.OrdinalIgnoreCase))
                    continue;

                string status = (sm.Certainty != null && sm.Certainty.Equals("Historical", StringComparison.OrdinalIgnoreCase))
                    ? "completed"
                    : "active";

                string medReqId = $"medreq-{Guid.NewGuid():N}";
                string doseStr = sm.Dose ?? sm.Dosage ?? "";
                string dosageText = $"{doseStr} {sm.Route} {sm.Frequency} {sm.Duration}".Trim();
                string? rxCode = sm.ConceptCode?.Replace("RxNorm:", "");

                var medReq = new Dictionary<string, object?>
                {
                    ["resourceType"] = "MedicationRequest",
                    ["id"] = medReqId,
                    ["status"] = status,
                    ["intent"] = "order",
                    ["medicationCodeableConcept"] = new Dictionary<string, object?>
                    {
                        ["text"] = sm.Drug,
                        ["coding"] = !string.IsNullOrWhiteSpace(rxCode) ? new[]
                        {
                            new Dictionary<string, object?>
                            {
                                ["system"] = "http://www.nlm.nih.gov/research/umls/rxnorm",
                                ["code"] = rxCode,
                                ["display"] = sm.Drug
                            }
                        } : Array.Empty<Dictionary<string, object?>>()
                    },
                    ["subject"] = new Dictionary<string, object?> { ["reference"] = subjectRef },
                    ["dosageInstruction"] = new[]
                    {
                        new Dictionary<string, object?>
                        {
                            ["text"] = dosageText,
                            ["route"] = sm.Route != null ? new Dictionary<string, object?> { ["text"] = sm.Route } : null,
                            ["timing"] = sm.Frequency != null ? new Dictionary<string, object?>
                            {
                                ["code"] = new Dictionary<string, object?> { ["text"] = sm.Frequency }
                            } : null
                        }
                    }
                };

                entries.Add(new Dictionary<string, object?>
                {
                    ["fullUrl"] = $"urn:uuid:{medReqId}",
                    ["resource"] = medReq
                });
            }
        }
        else if (nerResponse.Entities != null)
        {
            foreach (var e in nerResponse.Entities)
            {
                if (e.Category.Equals("MEDICATION", StringComparison.OrdinalIgnoreCase) &&
                    !(e.Certainty != null && e.Certainty.Equals("Negated", StringComparison.OrdinalIgnoreCase)))
                {
                    string medReqId = $"medreq-{Guid.NewGuid():N}";
                    string? rxCode = e.ConceptCode?.Replace("RxNorm:", "");

                    var medReq = new Dictionary<string, object?>
                    {
                        ["resourceType"] = "MedicationRequest",
                        ["id"] = medReqId,
                        ["status"] = "active",
                        ["intent"] = "order",
                        ["medicationCodeableConcept"] = new Dictionary<string, object?>
                        {
                            ["text"] = e.Text,
                            ["coding"] = !string.IsNullOrWhiteSpace(rxCode) ? new[]
                            {
                                new Dictionary<string, object?>
                                {
                                    ["system"] = "http://www.nlm.nih.gov/research/umls/rxnorm",
                                    ["code"] = rxCode,
                                    ["display"] = e.CanonicalName ?? e.Text
                                }
                            } : Array.Empty<Dictionary<string, object?>>()
                        },
                        ["subject"] = new Dictionary<string, object?> { ["reference"] = subjectRef }
                    };

                    entries.Add(new Dictionary<string, object?>
                    {
                        ["fullUrl"] = $"urn:uuid:{medReqId}",
                        ["resource"] = medReq
                    });
                }
            }
        }

        // 2. DiagnosticReport resources from LAB / INVESTIGATION entities
        if (nerResponse.Entities != null)
        {
            foreach (var e in nerResponse.Entities)
            {
                bool isLab = e.Category.Equals("LAB", StringComparison.OrdinalIgnoreCase) ||
                             e.Category.Equals("LAB_TEST", StringComparison.OrdinalIgnoreCase) ||
                             e.Category.Equals("INVESTIGATION", StringComparison.OrdinalIgnoreCase) ||
                             (e.ConceptCode != null && e.ConceptCode.StartsWith("LOINC:"));

                if (isLab && !(e.Certainty != null && e.Certainty.Equals("Negated", StringComparison.OrdinalIgnoreCase)))
                {
                    string diagId = $"diagreport-{Guid.NewGuid():N}";
                    string? loincCode = e.ConceptCode?.Replace("LOINC:", "");

                    var diagReport = new Dictionary<string, object?>
                    {
                        ["resourceType"] = "DiagnosticReport",
                        ["id"] = diagId,
                        ["status"] = "preliminary",
                        ["category"] = new[]
                        {
                            new Dictionary<string, object?>
                            {
                                ["coding"] = new[]
                                {
                                    new Dictionary<string, object?>
                                    {
                                        ["system"] = "http://terminology.hl7.org/CodeSystem/v2-0074",
                                        ["code"] = "LAB",
                                        ["display"] = "Laboratory"
                                    }
                                }
                            }
                        },
                        ["code"] = new Dictionary<string, object?>
                        {
                            ["text"] = e.Text,
                            ["coding"] = !string.IsNullOrWhiteSpace(loincCode) ? new[]
                            {
                                new Dictionary<string, object?>
                                {
                                    ["system"] = "http://loinc.org",
                                    ["code"] = loincCode,
                                    ["display"] = e.CanonicalName ?? e.Text
                                }
                            } : Array.Empty<Dictionary<string, object?>>()
                        },
                        ["subject"] = new Dictionary<string, object?> { ["reference"] = subjectRef },
                        ["effectiveDateTime"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:sszzz")
                    };

                    entries.Add(new Dictionary<string, object?>
                    {
                        ["fullUrl"] = $"urn:uuid:{diagId}",
                        ["resource"] = diagReport
                    });
                }
            }
        }

        return new Dictionary<string, object?>
        {
            ["resourceType"] = "Bundle",
            ["type"] = "collection",
            ["id"] = $"bundle-{Guid.NewGuid():N}",
            ["timestamp"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:sszzz"),
            ["entry"] = entries
        };
    }

    // Maps a persisted ClinicalExtractionResponse into AllergyIntolerance, MedicationStatement (for
    // historical/inpatient), MedicationRequest, and DiagnosticReport resources with RxNorm/LOINC codings.
    public static Dictionary<string, object?> ToMedicationRequestAndDiagnosticReportBundle(
        ClinicalExtractionResponse extraction,
        string? patientId = null)
    {
        string subjectRef = !string.IsNullOrWhiteSpace(patientId) ? $"Patient/{patientId}" : "urn:uuid:patient-subject";
        var entries = new List<Dictionary<string, object?>>();

        foreach (var med in extraction.Medications)
        {
            if (med.AssertionStatus.Equals("allergy", StringComparison.OrdinalIgnoreCase))
            {
                string allergyId = $"allergy-{Guid.NewGuid():N}";
                entries.Add(new Dictionary<string, object?>
                {
                    ["fullUrl"] = $"urn:uuid:{allergyId}",
                    ["resource"] = new Dictionary<string, object?>
                    {
                        ["resourceType"] = "AllergyIntolerance",
                        ["id"] = allergyId,
                        ["type"] = "allergy",
                        ["code"] = new Dictionary<string, object?> { ["text"] = med.Name },
                        ["patient"] = new Dictionary<string, object?> { ["reference"] = subjectRef }
                    }
                });
                continue;
            }
            if (med.AssertionStatus.Equals("negated", StringComparison.OrdinalIgnoreCase))
                continue;

            bool isHistoricalOrInpatient = med.AssertionStatus.Equals("historical", StringComparison.OrdinalIgnoreCase)
                || string.Equals(med.Provenance?.ClinicalContext?.GranularAssertionClass, "AdministeredInpatient", StringComparison.OrdinalIgnoreCase)
                || string.Equals(med.Provenance?.ClinicalContext?.GranularAssertionClass, "HistoricalPrior", StringComparison.OrdinalIgnoreCase);

            string dosageText = med.Instructions ?? $"{med.Dose} {med.Route} {med.Frequency} {med.Duration}".Trim();
            var rxCoding = med.Normalization.MatchedCode != null && System.Text.RegularExpressions.Regex.IsMatch(med.Normalization.MatchedCode, @"^\d+$") ? new[]
            {
                new Dictionary<string, object?>
                {
                    ["system"] = "http://www.nlm.nih.gov/research/umls/rxnorm",
                    ["code"] = med.Normalization.MatchedCode,
                    ["display"] = med.Normalization.DisplayName ?? med.Name
                }
            } : Array.Empty<Dictionary<string, object?>>();

            if (isHistoricalOrInpatient)
            {
                string medStmtId = $"medstmt-{Guid.NewGuid():N}";
                entries.Add(new Dictionary<string, object?>
                {
                    ["fullUrl"] = $"urn:uuid:{medStmtId}",
                    ["resource"] = new Dictionary<string, object?>
                    {
                        ["resourceType"] = "MedicationStatement",
                        ["id"] = medStmtId,
                        ["status"] = "completed",
                        ["medicationCodeableConcept"] = new Dictionary<string, object?>
                        {
                            ["text"] = med.Name,
                            ["coding"] = rxCoding
                        },
                        ["subject"] = new Dictionary<string, object?> { ["reference"] = subjectRef },
                        ["dosage"] = new[]
                        {
                            new Dictionary<string, object?>
                            {
                                ["text"] = dosageText,
                                ["route"] = med.Route != null ? new Dictionary<string, object?> { ["text"] = med.Route } : null
                            }
                        }
                    }
                });
                continue;
            }

            string status = med.AssertionStatus.Equals("discontinued", StringComparison.OrdinalIgnoreCase)
                ? "stopped"
                : med.AssertionStatus.Equals("held", StringComparison.OrdinalIgnoreCase) ? "on-hold"
                : med.AssertionStatus is "conditional" or "uncertain" || med.QualityFlags.Contains("COMPLEX_REGIMEN_REVIEW") ? "draft" : "active";

            string intent = med.AssertionStatus.Equals("new_order", StringComparison.OrdinalIgnoreCase)
                ? "order"
                : "plan";

            string medReqId = $"medreq-{Guid.NewGuid():N}";

            var medReq = new Dictionary<string, object?>
            {
                ["resourceType"] = "MedicationRequest",
                ["id"] = medReqId,
                ["status"] = status,
                ["intent"] = intent,
                ["medicationCodeableConcept"] = new Dictionary<string, object?>
                {
                    ["text"] = med.Name,
                    ["coding"] = rxCoding
                },
                ["subject"] = new Dictionary<string, object?> { ["reference"] = subjectRef },
                ["dosageInstruction"] = new[]
                {
                    new Dictionary<string, object?>
                    {
                        ["text"] = dosageText,
                        ["route"] = med.Route != null ? new Dictionary<string, object?> { ["text"] = med.Route } : null,
                        ["timing"] = med.Frequency != null ? new Dictionary<string, object?>
                        {
                            ["code"] = new Dictionary<string, object?> { ["text"] = med.Frequency }
                        } : null
                    }
                }
            };

            entries.Add(new Dictionary<string, object?>
            {
                ["fullUrl"] = $"urn:uuid:{medReqId}",
                ["resource"] = medReq
            });
        }

        foreach (var inv in extraction.Investigations)
        {
            if (inv.AssertionStatus.Equals("negated", StringComparison.OrdinalIgnoreCase))
                continue;

            string diagId = $"diagreport-{Guid.NewGuid():N}";
            string? loincCode = inv.MatchedCode ?? inv.Normalization.MatchedCode;
            var (catCode, catDisplay) = ClassifyDiagnosticCategory(inv.Name, inv.Specimen);

            var diagReport = new Dictionary<string, object?>
            {
                ["resourceType"] = "DiagnosticReport",
                ["id"] = diagId,
                ["status"] = string.IsNullOrWhiteSpace(inv.Status) ? "preliminary" : inv.Status,
                ["category"] = new[]
                {
                    new Dictionary<string, object?>
                    {
                        ["coding"] = new[]
                        {
                            new Dictionary<string, object?>
                            {
                                ["system"] = "http://terminology.hl7.org/CodeSystem/v2-0074",
                                ["code"] = catCode,
                                ["display"] = catDisplay
                            }
                        }
                    }
                },
                ["code"] = new Dictionary<string, object?>
                {
                    ["text"] = inv.Name,
                    ["coding"] = loincCode != null ? new[]
                    {
                        new Dictionary<string, object?>
                        {
                            ["system"] = "http://loinc.org",
                            ["code"] = loincCode,
                            ["display"] = inv.DisplayName ?? inv.Normalization.DisplayName ?? inv.Name
                        }
                    } : Array.Empty<Dictionary<string, object?>>()
                },
                ["subject"] = new Dictionary<string, object?> { ["reference"] = subjectRef },
                ["effectiveDateTime"] = extraction.ExtractedAt,
                ["conclusion"] = inv.ResultValue
            };

            entries.Add(new Dictionary<string, object?>
            {
                ["fullUrl"] = $"urn:uuid:{diagId}",
                ["resource"] = diagReport
            });
        }

        return new Dictionary<string, object?>
        {
            ["resourceType"] = "Bundle",
            ["type"] = "collection",
            ["id"] = $"bundle-{extraction.ExtractionId}",
            ["timestamp"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:sszzz"),
            ["entry"] = entries
        };
    }

    // Maps a persisted ClinicalExtractionResponse into the semantic interoperability profile:
    // anchors all resources to a source DocumentReference and machine-validated Provenance,
    // maps allergies/inpatient administrations/statements/draft proposals separately, and emits
    // ServiceRequest for ordered tests vs. Observation + DiagnosticReport for resulted tests.
    public static Dictionary<string, object?> ToClinicalInteroperabilityBundle(
        ClinicalExtractionResponse extraction,
        string? patientId = null)
    {
        string subjectRef = !string.IsNullOrWhiteSpace(patientId) ? $"Patient/{patientId}" : "urn:uuid:patient-subject";
        var entries = new List<Dictionary<string, object?>>();
        var targetReferences = new List<Dictionary<string, object?>>();

        string docRefId = $"docref-{extraction.ExtractionId}";
        entries.Add(new Dictionary<string, object?>
        {
            ["fullUrl"] = $"urn:uuid:{docRefId}",
            ["resource"] = new Dictionary<string, object?>
            {
                ["resourceType"] = "DocumentReference",
                ["id"] = docRefId,
                ["status"] = "current",
                ["docStatus"] = "preliminary",
                ["type"] = new Dictionary<string, object?> { ["text"] = "Clinical Note Extraction Source" },
                ["subject"] = new Dictionary<string, object?> { ["reference"] = subjectRef },
                ["date"] = extraction.ExtractedAt,
                ["description"] = $"Machine-extracted clinical summary ({extraction.ModelMetadata.ClinicalApprovalStatus ?? "machine_validated_unapproved"})"
            }
        });
        targetReferences.Add(new Dictionary<string, object?> { ["reference"] = $"urn:uuid:{docRefId}" });

        foreach (var med in extraction.Medications)
        {
            if (med.AssertionStatus.Equals("negated", StringComparison.OrdinalIgnoreCase)
                || string.Equals(med.Provenance?.ClinicalContext?.GranularAssertionClass, "Negated", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var rxCoding = med.Normalization.MatchedCode != null && System.Text.RegularExpressions.Regex.IsMatch(med.Normalization.MatchedCode, @"^\d+$")
                ? new[]
                {
                    new Dictionary<string, object?>
                    {
                        ["system"] = "http://www.nlm.nih.gov/research/umls/rxnorm",
                        ["code"] = med.Normalization.MatchedCode,
                        ["display"] = med.Normalization.DisplayName ?? med.Name
                    }
                }
                : Array.Empty<Dictionary<string, object?>>();

            string dosageText = med.Instructions ?? $"{med.Dose} {med.Route} {med.Frequency} {med.Duration}".Trim();

            if (med.AssertionStatus.Equals("allergy", StringComparison.OrdinalIgnoreCase)
                || string.Equals(med.Provenance?.ClinicalContext?.GranularAssertionClass, "AllergyReaction", StringComparison.OrdinalIgnoreCase))
            {
                string allergyId = $"allergy-{Guid.NewGuid():N}";
                entries.Add(new Dictionary<string, object?>
                {
                    ["fullUrl"] = $"urn:uuid:{allergyId}",
                    ["resource"] = new Dictionary<string, object?>
                    {
                        ["resourceType"] = "AllergyIntolerance",
                        ["id"] = allergyId,
                        ["verificationStatus"] = new Dictionary<string, object?>
                        {
                            ["coding"] = new[] { new Dictionary<string, object?> { ["system"] = "http://terminology.hl7.org/CodeSystem/allergyintolerance-verification", ["code"] = "unconfirmed" } }
                        },
                        ["type"] = "allergy",
                        ["code"] = new Dictionary<string, object?> { ["text"] = med.Name, ["coding"] = rxCoding },
                        ["patient"] = new Dictionary<string, object?> { ["reference"] = subjectRef }
                    }
                });
                targetReferences.Add(new Dictionary<string, object?> { ["reference"] = $"urn:uuid:{allergyId}" });
                continue;
            }

            bool isInpatientAdmin = string.Equals(med.Provenance?.ClinicalContext?.GranularAssertionClass, "AdministeredInpatient", StringComparison.OrdinalIgnoreCase)
                || (med.AssertionStatus.Equals("historical", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(med.Provenance?.ClinicalContext?.Section, "HOSPITAL_COURSE", StringComparison.OrdinalIgnoreCase));

            if (isInpatientAdmin)
            {
                string adminId = $"medadmin-{Guid.NewGuid():N}";
                entries.Add(new Dictionary<string, object?>
                {
                    ["fullUrl"] = $"urn:uuid:{adminId}",
                    ["resource"] = new Dictionary<string, object?>
                    {
                        ["resourceType"] = "MedicationAdministration",
                        ["id"] = adminId,
                        ["status"] = "completed",
                        ["medicationCodeableConcept"] = new Dictionary<string, object?> { ["text"] = med.Name, ["coding"] = rxCoding },
                        ["subject"] = new Dictionary<string, object?> { ["reference"] = subjectRef },
                        ["dosage"] = new Dictionary<string, object?>
                        {
                            ["text"] = dosageText,
                            ["route"] = med.Route != null ? new Dictionary<string, object?> { ["text"] = med.Route } : null
                        }
                    }
                });
                targetReferences.Add(new Dictionary<string, object?> { ["reference"] = $"urn:uuid:{adminId}" });
                continue;
            }

            bool isStatement = med.AssertionStatus.Equals("historical", StringComparison.OrdinalIgnoreCase)
                || med.AssertionStatus.Equals("current_medication", StringComparison.OrdinalIgnoreCase)
                || string.Equals(med.Provenance?.ClinicalContext?.GranularAssertionClass, "HistoricalPrior", StringComparison.OrdinalIgnoreCase)
                || string.Equals(med.Provenance?.ClinicalContext?.GranularAssertionClass, "ContinuedCurrent", StringComparison.OrdinalIgnoreCase);

            if (isStatement)
            {
                string stmtId = $"medstmt-{Guid.NewGuid():N}";
                string stmtStatus = med.AssertionStatus.Equals("historical", StringComparison.OrdinalIgnoreCase) ? "completed" : "active";
                entries.Add(new Dictionary<string, object?>
                {
                    ["fullUrl"] = $"urn:uuid:{stmtId}",
                    ["resource"] = new Dictionary<string, object?>
                    {
                        ["resourceType"] = "MedicationStatement",
                        ["id"] = stmtId,
                        ["status"] = stmtStatus,
                        ["medicationCodeableConcept"] = new Dictionary<string, object?> { ["text"] = med.Name, ["coding"] = rxCoding },
                        ["subject"] = new Dictionary<string, object?> { ["reference"] = subjectRef },
                        ["derivedFrom"] = new[] { new Dictionary<string, object?> { ["reference"] = $"urn:uuid:{docRefId}" } },
                        ["dosage"] = new[]
                        {
                            new Dictionary<string, object?>
                            {
                                ["text"] = dosageText,
                                ["route"] = med.Route != null ? new Dictionary<string, object?> { ["text"] = med.Route } : null
                            }
                        }
                    }
                });
                targetReferences.Add(new Dictionary<string, object?> { ["reference"] = $"urn:uuid:{stmtId}" });
                continue;
            }

            string reqId = $"medreq-{Guid.NewGuid():N}";
            string reqStatus = med.AssertionStatus.Equals("discontinued", StringComparison.OrdinalIgnoreCase)
                ? "stopped"
                : med.AssertionStatus.Equals("held", StringComparison.OrdinalIgnoreCase)
                    ? "on-hold"
                    : "draft"; // Unapproved machine-extracted proposal — never auto-promoted to active executable order.

            entries.Add(new Dictionary<string, object?>
            {
                ["fullUrl"] = $"urn:uuid:{reqId}",
                ["resource"] = new Dictionary<string, object?>
                {
                    ["resourceType"] = "MedicationRequest",
                    ["id"] = reqId,
                    ["status"] = reqStatus,
                    ["intent"] = "proposal",
                    ["medicationCodeableConcept"] = new Dictionary<string, object?> { ["text"] = med.Name, ["coding"] = rxCoding },
                    ["subject"] = new Dictionary<string, object?> { ["reference"] = subjectRef },
                    ["supportingInformation"] = new[] { new Dictionary<string, object?> { ["reference"] = $"urn:uuid:{docRefId}" } },
                    ["dosageInstruction"] = new[]
                    {
                        new Dictionary<string, object?>
                        {
                            ["text"] = dosageText,
                            ["route"] = med.Route != null ? new Dictionary<string, object?> { ["text"] = med.Route } : null,
                            ["timing"] = med.Frequency != null ? new Dictionary<string, object?>
                            {
                                ["code"] = new Dictionary<string, object?> { ["text"] = med.Frequency }
                            } : null
                        }
                    }
                }
            });
            targetReferences.Add(new Dictionary<string, object?> { ["reference"] = $"urn:uuid:{reqId}" });
        }

        foreach (var inv in extraction.Investigations)
        {
            if (inv.AssertionStatus.Equals("negated", StringComparison.OrdinalIgnoreCase)
                || string.Equals(inv.Provenance?.ClinicalContext?.GranularAssertionClass, "Negated", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string? loincCode = inv.MatchedCode ?? inv.Normalization.MatchedCode;
            var loincCoding = loincCode != null
                ? new[]
                {
                    new Dictionary<string, object?>
                    {
                        ["system"] = "http://loinc.org",
                        ["code"] = loincCode,
                        ["display"] = inv.DisplayName ?? inv.Normalization.DisplayName ?? inv.Name
                    }
                }
                : Array.Empty<Dictionary<string, object?>>();

            bool isOrderedOrPlanned = inv.AssertionStatus is "new_order" or "planned" or "conditional"
                || inv.Provenance?.ClinicalContext?.GranularAssertionClass is "Ordered" or "Planned" or "Conditional";

            if (isOrderedOrPlanned && string.IsNullOrWhiteSpace(inv.ResultValue))
            {
                string svcId = $"svcreq-{Guid.NewGuid():N}";
                entries.Add(new Dictionary<string, object?>
                {
                    ["fullUrl"] = $"urn:uuid:{svcId}",
                    ["resource"] = new Dictionary<string, object?>
                    {
                        ["resourceType"] = "ServiceRequest",
                        ["id"] = svcId,
                        ["status"] = "draft",
                        ["intent"] = "proposal",
                        ["code"] = new Dictionary<string, object?> { ["text"] = inv.Name, ["coding"] = loincCoding },
                        ["subject"] = new Dictionary<string, object?> { ["reference"] = subjectRef },
                        ["occurrenceString"] = inv.Timing,
                        ["supportingInfo"] = new[] { new Dictionary<string, object?> { ["reference"] = $"urn:uuid:{docRefId}" } }
                    }
                });
                targetReferences.Add(new Dictionary<string, object?> { ["reference"] = $"urn:uuid:{svcId}" });
                continue;
            }

            string? obsRef = null;
            if (!string.IsNullOrWhiteSpace(inv.ResultValue))
            {
                string obsId = $"obs-{Guid.NewGuid():N}";
                obsRef = $"urn:uuid:{obsId}";
                entries.Add(new Dictionary<string, object?>
                {
                    ["fullUrl"] = obsRef,
                    ["resource"] = new Dictionary<string, object?>
                    {
                        ["resourceType"] = "Observation",
                        ["id"] = obsId,
                        ["status"] = "preliminary",
                        ["code"] = new Dictionary<string, object?> { ["text"] = inv.Name, ["coding"] = loincCoding },
                        ["subject"] = new Dictionary<string, object?> { ["reference"] = subjectRef },
                        ["valueString"] = inv.ResultValue,
                        ["derivedFrom"] = new[] { new Dictionary<string, object?> { ["reference"] = $"urn:uuid:{docRefId}" } }
                    }
                });
                targetReferences.Add(new Dictionary<string, object?> { ["reference"] = obsRef });
            }

            string diagId = $"diagreport-{Guid.NewGuid():N}";
            var (catCode, catDisplay) = ClassifyDiagnosticCategory(inv.Name, inv.Specimen);
            entries.Add(new Dictionary<string, object?>
            {
                ["fullUrl"] = $"urn:uuid:{diagId}",
                ["resource"] = new Dictionary<string, object?>
                {
                    ["resourceType"] = "DiagnosticReport",
                    ["id"] = diagId,
                    ["status"] = "preliminary",
                    ["category"] = new[]
                    {
                        new Dictionary<string, object?>
                        {
                            ["coding"] = new[]
                            {
                                new Dictionary<string, object?>
                                {
                                    ["system"] = "http://terminology.hl7.org/CodeSystem/v2-0074",
                                    ["code"] = catCode,
                                    ["display"] = catDisplay
                                }
                            }
                        }
                    },
                    ["code"] = new Dictionary<string, object?> { ["text"] = inv.Name, ["coding"] = loincCoding },
                    ["subject"] = new Dictionary<string, object?> { ["reference"] = subjectRef },
                    ["result"] = obsRef != null ? new[] { new Dictionary<string, object?> { ["reference"] = obsRef } } : Array.Empty<Dictionary<string, object?>>(),
                    ["conclusion"] = inv.ResultValue
                }
            });
            targetReferences.Add(new Dictionary<string, object?> { ["reference"] = $"urn:uuid:{diagId}" });
        }

        string provId = $"prov-{extraction.ExtractionId}";
        entries.Add(new Dictionary<string, object?>
        {
            ["fullUrl"] = $"urn:uuid:{provId}",
            ["resource"] = new Dictionary<string, object?>
            {
                ["resourceType"] = "Provenance",
                ["id"] = provId,
                ["target"] = targetReferences,
                ["recorded"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:sszzz"),
                ["policy"] = new[] { "urn:apollo:clinical-extraction:machine-validated-unapproved" },
                ["agent"] = new[]
                {
                    new Dictionary<string, object?>
                    {
                        ["who"] = new Dictionary<string, object?>
                        {
                            ["display"] = $"{extraction.ModelMetadata.FinalExecutedProvider ?? extraction.ModelMetadata.Provider ?? "unknown_legacy_provider"}:{extraction.ModelMetadata.Model ?? extraction.ModelMetadata.ModelDeployment} ({extraction.ModelMetadata.ValidatorVersion ?? "validator"})"
                        }
                    }
                }
            }
        });

        return new Dictionary<string, object?>
        {
            ["resourceType"] = "Bundle",
            ["type"] = "collection",
            ["id"] = $"bundle-semantic-{extraction.ExtractionId}",
            ["timestamp"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:sszzz"),
            ["entry"] = entries
        };
    }

    // Classifies an investigation into HL7 v2-0074 diagnostic service section codes (RAD, MB, CG, or LAB).
    private static (string Code, string Display) ClassifyDiagnosticCategory(string name, string? specimen)
    {
        string combined = $"{name} {specimen}".ToLowerInvariant();
        if (System.Text.RegularExpressions.Regex.IsMatch(combined, @"\b(ct|mri|x-ray|xray|cxr|ultrasound|usg|echocardiogram|echo|pet|mammogram|radiograph|imaging)\b"))
            return ("RAD", "Radiology");
        if (System.Text.RegularExpressions.Regex.IsMatch(combined, @"\b(culture|sensitivity|gram\s+stain|microbiolog)\b"))
            return ("MB", "Microbiology");
        if (System.Text.RegularExpressions.Regex.IsMatch(combined, @"\b(karyotype|cytogenetic|fish|flt3|npm1|kras|nras|braf|mutation|molecular|sequencing)\b"))
            return ("CG", "Cytogenetics");
        return ("LAB", "Laboratory");
    }
}
