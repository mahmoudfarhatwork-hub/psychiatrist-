#!/usr/bin/env python3
"""Offline structural and SQLite schema smoke checks; does not validate SQLCipher encryption or compile WPF."""
from __future__ import annotations

import re
import sqlite3
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def fail(message: str) -> None:
    raise SystemExit(f"FAIL: {message}")


def validate_xml() -> int:
    files = list(ROOT.rglob("*.xaml")) + list(ROOT.rglob("*.csproj"))
    for path in files:
        try:
            ET.parse(path)
        except ET.ParseError as exc:
            fail(f"Malformed XML: {path.relative_to(ROOT)}: {exc}")
    return len(files)


def validate_xaml_handlers() -> int:
    count = 0
    event_names = {
        "Click", "Loaded", "Unloaded", "TextChanged", "SelectionChanged",
        "SelectedDateChanged", "PasswordChanged", "KeyDown", "KeyUp",
        "MouseDown", "MouseUp", "Checked", "Unchecked", "Closing",
        "Closed", "ContentRendered", "PreviewKeyDown", "Drop", "DragOver",
    }
    for xaml in ROOT.rglob("*.xaml"):
        tree = ET.parse(xaml)
        class_name = tree.getroot().attrib.get("{http://schemas.microsoft.com/winfx/2006/xaml}Class")
        if not class_name:
            continue
        cs = xaml.with_suffix(".xaml.cs")
        if not cs.exists():
            fail(f"Missing code-behind for {xaml.relative_to(ROOT)}")
        code = cs.read_text(encoding="utf-8")
        for element in tree.iter():
            for attribute, value in element.attrib.items():
                local_name = attribute.rsplit("}", 1)[-1]
                if local_name in event_names and re.fullmatch(r"[A-Za-z_][A-Za-z0-9_]*", value):
                    if not re.search(rf"\b{re.escape(value)}\s*\(", code):
                        fail(f"XAML event handler {value} not found in {cs.relative_to(ROOT)}")
                    count += 1
    return count


def extract_schema() -> str:
    path = ROOT / "src/Clinic.Infrastructure/Data/ClinicSchema.cs"
    source = path.read_text(encoding="utf-8")
    match = re.search(r'public const string Sql = """\n(.*?)\n\s*""";', source, re.S)
    if not match:
        fail("Could not locate raw SQL schema string")
    raw = match.group(1)
    lines = raw.splitlines()
    return "\n".join(line[4:] if line.startswith("    ") else line for line in lines)


def validate_schema() -> tuple[int, int]:
    connection = sqlite3.connect(":memory:")
    connection.execute("PRAGMA foreign_keys=ON")
    try:
        connection.executescript(extract_schema())
        tables = connection.execute("SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'").fetchone()[0]
        triggers = connection.execute("SELECT COUNT(*) FROM sqlite_master WHERE type='trigger'").fetchone()[0]
        if tables < 20:
            fail(f"Unexpectedly few schema tables: {tables}")
        if triggers < 6:
            fail(f"Expected immutable-history/audit triggers; found {triggers}")

        patient_id = "11111111-1111-4111-8111-111111111111"
        session_id = "22222222-2222-4222-8222-222222222222"
        now = "2026-12-01T12:00:00+00:00"
        connection.execute(
            "INSERT INTO Patients(PatientId,FileNumber,FullName,Status,CreatedAt,UpdatedAt) VALUES(?,?,?,?,?,?)",
            (patient_id, "PAT-00001", "Synthetic Test Patient", 0, now, now),
        )
        connection.execute(
            "INSERT INTO Sessions(SessionId,PatientId,StartedAt,DurationMinutes,SessionType,Status,CreatedAt) VALUES(?,?,?,?,?,?,?)",
            (session_id, patient_id, now, 50, "FollowUp", 0, now),
        )
        note_id = "33333333-3333-4333-8333-333333333333"
        connection.execute(
            "INSERT INTO SessionNotes(NoteId,SessionId,VersionNo,IsCurrent,SubjectiveNotes,CreatedAt) VALUES(?,?,?,?,?,?)",
            (note_id, session_id, 1, 1, "Synthetic note", now),
        )
        # Retiring the old version is permitted; changing its clinical text is not.
        connection.execute("UPDATE SessionNotes SET IsCurrent=0 WHERE NoteId=?", (note_id,))
        for sql in (
            "UPDATE SessionNotes SET SubjectiveNotes='tampered' WHERE NoteId=?",
            "DELETE FROM SessionNotes WHERE NoteId=?",
        ):
            try:
                connection.execute(sql, (note_id,))
            except sqlite3.IntegrityError:
                pass
            else:
                fail("Session note history trigger did not reject an immutable-history mutation")

        history_id = "44444444-4444-4444-8444-444444444444"
        connection.execute(
            "INSERT INTO PatientClinicalHistory(HistoryVersionId,PatientId,VersionNo,IsCurrent,MedicalSummary,CreatedAt) VALUES(?,?,?,?,?,?)",
            (history_id, patient_id, 1, 1, "Synthetic history", now),
        )
        connection.execute("UPDATE PatientClinicalHistory SET IsCurrent=0 WHERE HistoryVersionId=?", (history_id,))
        try:
            connection.execute("UPDATE PatientClinicalHistory SET MedicalSummary='tampered' WHERE HistoryVersionId=?", (history_id,))
        except sqlite3.IntegrityError:
            pass
        else:
            fail("Clinical history trigger did not reject content mutation")

        audit_id = "55555555-5555-4555-8555-555555555555"
        connection.execute(
            "INSERT INTO AuditLogs(AuditId,OccurredAt,Action,EntityType,EntityId,Outcome,ChangeSummary,AppVersion) VALUES(?,?,?,?,?,?,?,?)",
            (audit_id, now, "SyntheticTest", "Patient", patient_id, "Success", None, "test"),
        )
        for mutation in (
            ("UPDATE AuditLogs SET Action='Tampered' WHERE AuditId=?", audit_id),
            ("DELETE FROM AuditLogs WHERE AuditId=?", audit_id),
        ):
            try:
                connection.execute(mutation[0], (mutation[1],))
            except sqlite3.IntegrityError:
                pass
            else:
                fail("Audit log trigger did not reject mutation")

        consent_id = "88888888-8888-4888-8888-888888888888"
        connection.execute(
            "INSERT INTO Consents(ConsentId,PatientId,ConsentType,FormVersion,RecordedAt,Method,IsWithdrawn,Notes) VALUES(?,?,?,?,?,?,?,?)",
            (consent_id, patient_id, "Synthetic consent", "1.0", now, "PaperSignature", 0, None),
        )
        connection.execute(
            "UPDATE Consents SET IsWithdrawn=1,Notes='Withdrawal recorded at synthetic timestamp' WHERE ConsentId=?",
            (consent_id,),
        )
        consent_state = connection.execute("SELECT IsWithdrawn,Notes FROM Consents WHERE ConsentId=?", (consent_id,)).fetchone()
        if consent_state[0] != 1 or "Withdrawal recorded" not in consent_state[1]:
            fail("Consent withdrawal evidence was not retained")

        evidence_id = "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa"
        connection.execute(
            "INSERT INTO Attachments(AttachmentId,PatientId,SessionId,DisplayName,MediaType,PlainSize,EncryptedPath,Sha256,CreatedAt) VALUES(?,?,?,?,?,?,?,?,?)",
            (evidence_id, patient_id, None, "synthetic-consent.pdf", "application/pdf", 12, "synthetic.enc", "0" * 64, now),
        )
        connection.execute(
            "INSERT INTO ConsentEvidence(ConsentId,AttachmentId,LinkedAt) VALUES(?,?,?)",
            (consent_id, evidence_id, now),
        )
        connection.execute(
            "INSERT INTO Patients(PatientId,FileNumber,FullName,Status,CreatedAt,UpdatedAt) VALUES(?,?,?,?,?,?)",
            ("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb", "PAT-SYNTH-OTHER", "Synthetic Other Patient", 0, now, now),
        )
        connection.execute(
            "INSERT INTO Attachments(AttachmentId,PatientId,SessionId,DisplayName,MediaType,PlainSize,EncryptedPath,Sha256,CreatedAt) VALUES(?,?,?,?,?,?,?,?,?)",
            ("cccccccc-cccc-4ccc-8ccc-cccccccccccc", "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb", None,
             "other-consent.pdf", "application/pdf", 12, "other.enc", "0" * 64, now),
        )
        try:
            connection.execute(
                "INSERT INTO ConsentEvidence(ConsentId,AttachmentId,LinkedAt) VALUES(?,?,?)",
                (consent_id, "cccccccc-cccc-4ccc-8ccc-cccccccccccc", now),
            )
        except sqlite3.IntegrityError:
            pass
        else:
            fail("Consent evidence accepted an attachment belonging to another patient")
        for sql in (
            "UPDATE ConsentEvidence SET LinkedAt='tampered' WHERE ConsentId=?",
            "DELETE FROM ConsentEvidence WHERE ConsentId=?",
        ):
            try:
                connection.execute(sql, (consent_id,))
            except sqlite3.IntegrityError:
                pass
            else:
                fail("Consent evidence link was mutable or deletable")

        template_v1 = "99999999-9999-4999-8999-999999999991"
        template_v2 = "99999999-9999-4999-8999-999999999992"
        question_v1 = "99999999-9999-4999-8999-999999999993"
        question_v2 = "99999999-9999-4999-8999-999999999994"
        assessment_id = "99999999-9999-4999-8999-999999999995"
        result_id = "99999999-9999-4999-8999-999999999996"
        connection.execute(
            "INSERT INTO AssessmentTemplates(TemplateId,Name,VersionNo,Description,ScoringMethod,IsActive,CreatedAt) VALUES(?,?,?,?,?,?,?)",
            (template_v1, "Synthetic Assessment", 1, None, None, 1, now),
        )
        connection.execute(
            "INSERT INTO AssessmentQuestions(QuestionId,TemplateId,Prompt,AnswerType,OptionsJson,ScoreRuleJson,SortOrder) VALUES(?,?,?,?,?,?,?)",
            (question_v1, template_v1, "Synthetic question v1", "Text", None, None, 0),
        )
        connection.execute(
            "INSERT INTO Assessments(AssessmentId,PatientId,TemplateId,TemplateVersion,TakenAt,TotalScore,Notes,CreatedAt) VALUES(?,?,?,?,?,?,?,?)",
            (assessment_id, patient_id, template_v1, 1, now, None, None, now),
        )
        connection.execute(
            "INSERT INTO AssessmentResults(ResultId,AssessmentId,QuestionId,AnswerJson,Score,Notes) VALUES(?,?,?,?,?,?)",
            (result_id, assessment_id, question_v1, '"synthetic answer"', None, None),
        )
        # A prior template may only be retired; its identity and clinical content stay immutable.
        connection.execute("UPDATE AssessmentTemplates SET IsActive=0 WHERE TemplateId=?", (template_v1,))
        connection.execute(
            "INSERT INTO AssessmentTemplates(TemplateId,Name,VersionNo,Description,ScoringMethod,IsActive,CreatedAt) VALUES(?,?,?,?,?,?,?)",
            (template_v2, "Synthetic Assessment", 2, None, None, 1, now),
        )
        connection.execute(
            "INSERT INTO AssessmentQuestions(QuestionId,TemplateId,Prompt,AnswerType,OptionsJson,ScoreRuleJson,SortOrder) VALUES(?,?,?,?,?,?,?)",
            (question_v2, template_v2, "Synthetic question v2", "Text", None, None, 0),
        )
        immutable_mutations = (
            ("UPDATE AssessmentTemplates SET Name='Tampered' WHERE TemplateId=?", template_v1),
            ("UPDATE AssessmentTemplates SET IsActive=1 WHERE TemplateId=?", template_v1),
            ("DELETE FROM AssessmentTemplates WHERE TemplateId=?", template_v1),
            ("UPDATE AssessmentQuestions SET Prompt='Tampered' WHERE QuestionId=?", question_v1),
            ("DELETE FROM AssessmentQuestions WHERE QuestionId=?", question_v1),
            ("UPDATE Assessments SET TotalScore=999 WHERE AssessmentId=?", assessment_id),
            ("DELETE FROM Assessments WHERE AssessmentId=?", assessment_id),
            ("UPDATE AssessmentResults SET AnswerJson='Tampered' WHERE ResultId=?", result_id),
            ("DELETE FROM AssessmentResults WHERE ResultId=?", result_id),
        )
        for sql, key in immutable_mutations:
            try:
                connection.execute(sql, (key,))
            except sqlite3.IntegrityError:
                pass
            else:
                fail("Assessment version/result immutability trigger did not reject a mutation")
        try:
            connection.execute(
                "INSERT INTO AssessmentResults(ResultId,AssessmentId,QuestionId,AnswerJson,Score,Notes) VALUES(?,?,?,?,?,?)",
                ("99999999-9999-4999-8999-999999999997", assessment_id, question_v2, '"wrong template"', None, None),
            )
        except sqlite3.IntegrityError:
            pass
        else:
            fail("Assessment result accepted a question from another template version")

        prescription_id = "99999999-9999-4999-8999-999999999981"
        prescription_v1 = "99999999-9999-4999-8999-999999999982"
        prescription_v2 = "99999999-9999-4999-8999-999999999983"
        prescription_item = "99999999-9999-4999-8999-999999999984"
        connection.execute(
            "INSERT INTO Prescriptions(PrescriptionId,PatientId,IssuedAt,VersionNo,Notes,Status,CreatedAt) VALUES(?,?,?,?,?,?,?)",
            (prescription_id, patient_id, now, 1, "Synthetic prescription", "Recorded", now),
        )
        connection.execute(
            "INSERT INTO PrescriptionVersions(VersionId,PrescriptionId,VersionNo,IssuedAt,Notes,Status,CreatedAt) VALUES(?,?,?,?,?,?,?)",
            (prescription_v1, prescription_id, 1, now, "Synthetic v1", "Recorded", now),
        )
        connection.execute(
            "INSERT INTO PrescriptionItems(ItemId,VersionId,MedicationName,Dose,Route,Frequency,Duration,Instructions,SortOrder) VALUES(?,?,?,?,?,?,?,?,?)",
            (prescription_item, prescription_v1, "Synthetic medicine", "Doctor-entered dose", None, None, None, None, 0),
        )
        connection.execute(
            "INSERT INTO PrescriptionVersions(VersionId,PrescriptionId,VersionNo,IssuedAt,Notes,Status,CreatedAt) VALUES(?,?,?,?,?,?,?)",
            (prescription_v2, prescription_id, 2, now, "Synthetic v2", "Recorded", now),
        )
        connection.execute(
            "INSERT INTO PrescriptionItems(ItemId,VersionId,MedicationName,Dose,Route,Frequency,Duration,Instructions,SortOrder) VALUES(?,?,?,?,?,?,?,?,?)",
            ("99999999-9999-4999-8999-999999999985", prescription_v2, "Synthetic medicine", "Updated clinician entry", None, None, None, None, 0),
        )
        prescription_mutations = (
            ("UPDATE Prescriptions SET Notes='Tampered' WHERE PrescriptionId=?", prescription_id),
            ("DELETE FROM Prescriptions WHERE PrescriptionId=?", prescription_id),
            ("UPDATE PrescriptionVersions SET Notes='Tampered' WHERE VersionId=?", prescription_v1),
            ("DELETE FROM PrescriptionVersions WHERE VersionId=?", prescription_v1),
            ("UPDATE PrescriptionItems SET Dose='Tampered' WHERE ItemId=?", prescription_item),
            ("DELETE FROM PrescriptionItems WHERE ItemId=?", prescription_item),
        )
        for sql, key in prescription_mutations:
            try:
                connection.execute(sql, (key,))
            except sqlite3.IntegrityError:
                pass
            else:
                fail("Prescription history immutability trigger did not reject a mutation")
        try:
            connection.execute(
                "INSERT INTO PrescriptionVersions(VersionId,PrescriptionId,VersionNo,IssuedAt,Notes,Status,CreatedAt) VALUES(?,?,?,?,?,?,?)",
                ("99999999-9999-4999-8999-999999999986", prescription_id, 4, now, None, "Recorded", now),
            )
        except sqlite3.IntegrityError:
            pass
        else:
            fail("Prescription version sequence trigger accepted a skipped version")

        field_v1 = "99999999-9999-4999-8999-999999999971"
        field_v2 = "99999999-9999-4999-8999-999999999972"
        field_value = "99999999-9999-4999-8999-999999999973"
        connection.execute(
            "INSERT INTO CustomFieldDefinitions(FieldId,SectionName,FieldName,DataType,IsRequired,SortOrder,TemplateVersion,IsActive,CreatedAt) VALUES(?,?,?,?,?,?,?,?,?)",
            (field_v1, "Synthetic section", "Synthetic field", "Text", 1, 0, 1, 1, now),
        )
        connection.execute(
            "INSERT INTO CustomFieldValues(ValueId,PatientId,SessionId,FieldId,TemplateVersion,ValueJson,CreatedAt) VALUES(?,?,?,?,?,?,?)",
            (field_value, patient_id, None, field_v1, 1, '"synthetic value"', now),
        )
        # A new definition version retires but never mutates the old definition or its values.
        connection.execute("UPDATE CustomFieldDefinitions SET IsActive=0 WHERE FieldId=?", (field_v1,))
        connection.execute(
            "INSERT INTO CustomFieldDefinitions(FieldId,SectionName,FieldName,DataType,IsRequired,SortOrder,TemplateVersion,IsActive,CreatedAt) VALUES(?,?,?,?,?,?,?,?,?)",
            (field_v2, "Synthetic section", "Synthetic field", "Number", 1, 0, 2, 1, now),
        )
        connection.execute(
            "INSERT INTO CustomFieldValues(ValueId,PatientId,SessionId,FieldId,TemplateVersion,ValueJson,CreatedAt) VALUES(?,?,?,?,?,?,?)",
            ("99999999-9999-4999-8999-999999999974", patient_id, None, field_v2, 2, "123.5", now),
        )
        field_mutations = (
            ("UPDATE CustomFieldDefinitions SET FieldName='Tampered' WHERE FieldId=?", field_v1),
            ("UPDATE CustomFieldDefinitions SET IsActive=1 WHERE FieldId=?", field_v1),
            ("DELETE FROM CustomFieldDefinitions WHERE FieldId=?", field_v1),
            ("UPDATE CustomFieldValues SET ValueJson='Tampered' WHERE ValueId=?", field_value),
            ("DELETE FROM CustomFieldValues WHERE ValueId=?", field_value),
        )
        for sql, key in field_mutations:
            try:
                connection.execute(sql, (key,))
            except sqlite3.IntegrityError:
                pass
            else:
                fail("Custom-field definition/value immutability trigger did not reject a mutation")
        try:
            connection.execute(
                "INSERT INTO CustomFieldValues(ValueId,PatientId,SessionId,FieldId,TemplateVersion,ValueJson,CreatedAt) VALUES(?,?,?,?,?,?,?)",
                ("99999999-9999-4999-8999-999999999975", patient_id, None, field_v2, 1, '"wrong version"', now),
            )
        except sqlite3.IntegrityError:
            pass
        else:
            fail("Custom field value accepted a mismatched definition version")
        try:
            connection.execute(
                "INSERT INTO CustomFieldValues(ValueId,PatientId,SessionId,FieldId,TemplateVersion,ValueJson,CreatedAt) VALUES(?,?,?,?,?,?,?)",
                ("99999999-9999-4999-8999-999999999976", patient_id, session_id, field_v2, 2, '"two owners"', now),
            )
        except sqlite3.IntegrityError:
            pass
        else:
            fail("Custom field value accepted two owners")

        payment_id = "66666666-6666-4666-8666-666666666666"
        expense_id = "77777777-7777-4777-8777-777777777777"
        connection.execute(
            "INSERT INTO Payments(PaymentId,PatientId,SessionId,AmountMinor,Currency,PaidAt,Method,ReceiptNumber,Notes,CreatedAt) VALUES(?,?,?,?,?,?,?,?,?,?)",
            (payment_id, patient_id, None, 12550, "EGP", now, "Cash", "RCPT-SYNTHETIC-0001", None, now),
        )
        connection.execute(
            "INSERT INTO Expenses(ExpenseId,Category,AmountMinor,Currency,SpentAt,Description,CreatedAt) VALUES(?,?,?,?,?,?,?)",
            (expense_id, "Synthetic", 2550, "EGP", now, "Synthetic expense", now),
        )
        totals = connection.execute(
            "SELECT (SELECT COALESCE(SUM(AmountMinor),0) FROM Payments WHERE Currency='EGP'), "
            "(SELECT COALESCE(SUM(AmountMinor),0) FROM Expenses WHERE Currency='EGP')"
        ).fetchone()
        if totals != (12550, 2550) or totals[0] - totals[1] != 10000:
            fail(f"Finance aggregate smoke test failed: {totals}")

        fk_errors = connection.execute("PRAGMA foreign_key_check").fetchall()
        if fk_errors:
            fail(f"Foreign key check failed: {fk_errors}")
        return tables, triggers
    finally:
        connection.close()


def main() -> None:
    xml_count = validate_xml()
    handler_count = validate_xaml_handlers()
    tables, triggers = validate_schema()
    print(f"PASS: {xml_count} XAML/project XML files parsed")
    print(f"PASS: {handler_count} XAML event-handler references resolved")
    print(f"PASS: SQLite schema created ({tables} tables, {triggers} triggers)")
    print("PASS: synthetic FK, clinical/session/assessment/prescription/custom-field immutability, template/field version ownership, prescription version sequencing, append-only audit, consent withdrawal retention and same-patient immutable evidence links, and finance aggregate checks")
    print("LIMITATION: this script does not compile C#, execute WPF, or verify SQLCipher encryption/licensing.")


if __name__ == "__main__":
    try:
        main()
    except SystemExit:
        raise
    except Exception as exc:
        fail(f"Unexpected validation exception: {type(exc).__name__}: {exc}")
