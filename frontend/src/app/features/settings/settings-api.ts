import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiClient } from '../../core/api/api-client';
import { handledHere } from '../../core/api/error-interceptor';

/**
 * The work schedule (docs/SPEC.md §4.4, "Setările generale"): the work days as ISO numbers, 1 Monday to 7
 * Sunday, the hours as HH:mm, and the time zone of the server's configuration, which no page changes.
 */
export interface WorkScheduleDto {
  days: number[];
  start: string;
  end: string;
  timeZone: string;
}

export type WorkScheduleChange = Omit<WorkScheduleDto, 'timeZone'>;

/** A chat model of the server's list, with its list prices in dollars a million tokens: what it costs, not what was spent. */
export interface ChatModelPriceDto {
  id: string;
  name: string;
  inputUsdPerMillionTokens: number;
  outputUsdPerMillionTokens: number;
}

/**
 * The card "Model de chat" (docs/SPEC.md §25.2): the models in the server's order and the default one's id. With
 * the chat off, the list is empty and there is no default.
 */
export interface ChatModelSettingsDto {
  enabled: boolean;
  models: ChatModelPriceDto[];
  defaultModel: string | null;
}

/**
 * Anyone signed in reads the schedule; settings.manage changes it, which the API checks in the database. The chat
 * model is settings.manage's alone, to read too.
 */
@Injectable({ providedIn: 'root' })
export class SettingsApi {
  private readonly api = inject(ApiClient);

  workSchedule(): Observable<WorkScheduleDto> {
    return this.api.get<WorkScheduleDto>('/settings/work-schedule');
  }

  saveWorkSchedule(schedule: WorkScheduleChange): Observable<WorkScheduleDto> {
    return this.api.put<WorkScheduleDto>('/settings/work-schedule', schedule);
  }

  chatModel(): Observable<ChatModelSettingsDto> {
    return this.api.get<ChatModelSettingsDto>('/settings/chat-model');
  }

  /** The card says a change made meanwhile itself, with its own text: the interceptor's is the schedule's. */
  saveChatModel(defaultModel: string): Observable<ChatModelSettingsDto> {
    return this.api.put<ChatModelSettingsDto>(
      '/settings/chat-model',
      { defaultModel },
      { context: handledHere('Settings.ChangedMeanwhile') },
    );
  }
}
