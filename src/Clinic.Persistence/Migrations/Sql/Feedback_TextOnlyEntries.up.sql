-- Owner decision 2026-11-03: Sales / Reception records the patient's words about a Doctor (rating optional, comment required by the API);
-- a patient is "done" once any feedback of theirs exists. J4 re-validates Feedback Request Pending at patient level, so the Worker may
-- read the two patient_id columns — still never ratings, comments or tokens.
GRANT SELECT (patient_id) ON feedback.feedback_requests TO clinic_worker;
GRANT SELECT (patient_id) ON feedback.feedback_entries TO clinic_worker;
