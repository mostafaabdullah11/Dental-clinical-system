-- Owner decision 2026-10-31: the Doctor's standing working week, defined and changed by the Manager only. Live ranges of one
-- weekday never overlap (withdrawn ranges are history). Appointments stay unconstrained (Q-APP-1/2).
ALTER TABLE scheduling.doctor_working_hours
    ADD CONSTRAINT ex_doctor_working_hours_no_overlap
    EXCLUDE USING gist (doctor_id WITH =, weekday WITH =, tsrange(DATE '2000-01-02' + start_time, DATE '2000-01-02' + end_time) WITH &&)
    WHERE (withdrawn_at IS NULL);

-- Least privilege (SECURITY_DESIGN.md §15): no DELETE; the schedule row moves only its update stamp, ranges are only withdrawn.
GRANT SELECT, INSERT ON scheduling.doctor_working_schedules, scheduling.doctor_working_hours TO clinic_app;
GRANT UPDATE (updated_at, updated_by_user_id) ON scheduling.doctor_working_schedules TO clinic_app;
GRANT UPDATE (withdrawn_at) ON scheduling.doctor_working_hours TO clinic_app;
GRANT SELECT ON scheduling.doctor_working_schedules, scheduling.doctor_working_hours TO clinic_backup;
