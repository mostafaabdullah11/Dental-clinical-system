// The Doctor's day (start page, queue and the live handoff), as pure functions so they are unit-tested.
import type { DoctorAppointment, DoctorQueueItem, DoctorToday } from '../api/task3';

export interface DoctorKpi {
  key: 'waiting' | 'confirmed' | 'completed';
  label: string;
  value: number;
}

/** Exactly the three Owner-approved figures (2026-10-31); nothing else is counted on the start page. */
export function doctorKpis(today: DoctorToday): DoctorKpi[] {
  return [
    { key: 'waiting', label: 'في الانتظار الآن', value: today.queue.length },
    { key: 'confirmed', label: 'المؤكد اليوم', value: today.appointments.filter((a) => a.status === 'Confirmed').length },
    { key: 'completed', label: 'مكتملة اليوم', value: today.appointments.filter((a) => a.status === 'Completed').length },
  ];
}

/** The next few open appointments from now on that are not already waiting (compact "upcoming" list). */
export function upcomingAppointments(appointments: DoctorAppointment[], nowIso: string, limit = 5): DoctorAppointment[] {
  return appointments
    .filter((a) => (a.status === 'Scheduled' || a.status === 'Confirmed') && !a.arrivedAt && a.startAt >= nowIso)
    .sort((a, b) => a.startAt.localeCompare(b.startAt))
    .slice(0, limit);
}

/** Queue items that were not in the previous snapshot (the first snapshot never announces anything). */
export function newArrivals(previous: Set<string> | null, queue: DoctorQueueItem[]): DoctorQueueItem[] {
  return previous === null ? [] : queue.filter((q) => !previous.has(q.appointmentId));
}

/**
 * The Doctor is inside an active Visit (an editable own Visit is open on screen). Then an arrival is only a small notice and the
 * Visit screen is never replaced; anywhere else the arrival is surfaced prominently.
 */
export function isBusy(activeVisitId: string | null): boolean {
  return activeVisitId !== null;
}

export interface ServerSentEvent {
  event: string;
  data: string;
}

/**
 * Splits a Server-Sent Events buffer into complete events and the unfinished rest (comments / keep-alives are skipped). Used with
 * fetch (not EventSource) so the page sees 401 / 403 and stops instead of retrying blindly.
 */
export function parseServerSentEvents(buffer: string): { events: ServerSentEvent[]; rest: string } {
  const normalized = buffer.replace(/\r\n/g, '\n');
  const blocks = normalized.split('\n\n');
  const rest = blocks.pop() ?? '';
  const events: ServerSentEvent[] = [];
  for (const block of blocks) {
    let event = 'message';
    const data: string[] = [];
    for (const line of block.split('\n')) {
      if (line.startsWith('event:')) {
        event = line.slice(6).trim();
      } else if (line.startsWith('data:')) {
        data.push(line.slice(5).replace(/^ /, ''));
      }
    }
    if (data.length > 0) {
      events.push({ event, data: data.join('\n') });
    }
  }
  return { events, rest };
}
