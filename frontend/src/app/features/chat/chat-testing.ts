import { Observable, from } from 'rxjs';
import {
  ChatAnswerDto,
  ChatAnswerEvent,
  ChatConversationDto,
  ChatConversationSummaryDto,
  ChatCostPeriodDto,
  ChatCostsDto,
  ChatModelCostsDto,
  ChatModelDto,
  ChatQuestionDto,
  ChatSourceDto,
} from './models';

/** The chat's answers for the specs, each with what a test changes given by `changes`. */

export const CONVERSATION_ID = '0193a3c0-0000-7000-8000-000000000001';
export const OTHER_CONVERSATION_ID = '0193a3c0-0000-7000-8000-000000000002';

/** The server's three models, Sonnet the default (docs/SPEC.md §25.1). */
export const HAIKU: ChatModelDto = { id: 'claude-haiku-5-5', name: 'Haiku 5.5' };
export const SONNET: ChatModelDto = { id: 'claude-sonnet-5-5', name: 'Sonnet 5.5' };
export const OPUS: ChatModelDto = { id: 'claude-opus-5-5', name: 'Opus 5.5' };

export function aSource(changes: Partial<ChatSourceDto> = {}): ChatSourceDto {
  return {
    id: '0193a3c0-0000-7000-8000-0000000000a1',
    key: 'KAN-12',
    title: 'Raport lunar pentru client',
    projectId: '0193a3c0-0000-7000-8000-0000000000b1',
    projectKey: 'KAN',
    projectName: 'Kanabol',
    archived: false,
    ...changes,
  };
}

export function anAnswer(changes: Partial<ChatAnswerDto> = {}): ChatAnswerDto {
  return {
    text: 'Da: **KAN-12** e despre raportul lunar.',
    outcome: 'Answered',
    sources: [aSource()],
    searches: [
      {
        query: 'raport lunar',
        project: null,
        person: null,
        from: null,
        to: null,
        date: 'Created',
        includeArchived: false,
        found: 5,
      },
    ],
    figures: [],
    tokens: { search: 12, input: 8240, output: 312 },
    conversationId: CONVERSATION_ID,
    model: SONNET,
    ...changes,
  };
}

/** The id of the answer that flows, from its first event, for "Oprește" (docs/SPEC.md §28.6). */
export const ANSWER_ID = '0193a3c0-0000-7000-8000-0000000000d1';

/** An answer as it flows (docs/SPEC.md §28.6): its id, its text in the pieces given, then the whole answer. */
export function answerEvents(
  answer: ChatAnswerDto = anAnswer(),
  pieces: string[] = [],
): Observable<ChatAnswerEvent> {
  return from<ChatAnswerEvent[]>([
    { kind: 'started', answerId: ANSWER_ID },
    ...pieces.map((text): ChatAnswerEvent => ({ kind: 'text', text })),
    { kind: 'answer', answer },
  ]);
}

export function aQuestion(changes: Partial<ChatQuestionDto> = {}): ChatQuestionDto {
  const answer = anAnswer();
  return {
    id: '0193a3c0-0000-7000-8000-0000000000c1',
    question: 'Avem vreun task despre raportul lunar?',
    includeArchived: false,
    text: answer.text,
    outcome: answer.outcome,
    sources: answer.sources,
    searches: answer.searches,
    figures: answer.figures,
    tokens: answer.tokens,
    askedAt: '2026-12-05T09:30:00Z',
    model: answer.model,
    ...changes,
  };
}

export function aConversation(changes: Partial<ChatConversationDto> = {}): ChatConversationDto {
  return {
    id: CONVERSATION_ID,
    title: 'Raportul lunar pentru client',
    startedAt: '2026-12-05T09:30:00Z',
    lastAskedAt: '2026-12-05T09:30:00Z',
    questions: [aQuestion()],
    model: SONNET,
    ...changes,
  };
}

export function aSummary(
  changes: Partial<ChatConversationSummaryDto> = {},
): ChatConversationSummaryDto {
  return {
    id: CONVERSATION_ID,
    title: 'Raportul lunar pentru client',
    startedAt: '2026-12-05T09:30:00Z',
    lastAskedAt: '2026-12-05T09:30:00Z',
    questionCount: 1,
    ...changes,
  };
}

export function aCostPeriod(changes: Partial<ChatCostPeriodDto> = {}): ChatCostPeriodDto {
  return {
    from: '2026-12-01',
    to: '2026-12-31',
    chat: {
      calls: 40,
      inputTokens: 120_000,
      outputTokens: 9_000,
      cacheWriteTokens: 4_000,
      cacheReadTokens: 80_000,
      costUsd: 3.4,
      callsWithoutCost: 0,
    },
    search: { calls: 60, tokens: 900, costUsd: 0.0001, callsWithoutCost: 0 },
    vectorization: { calls: 30, tokens: 15_000, costUsd: 0.0199, callsWithoutCost: 0 },
    costUsd: 3.42,
    callsWithoutCost: 0,
    ...changes,
  };
}

export function aModelCosts(changes: Partial<ChatModelCostsDto> = {}): ChatModelCostsDto {
  return {
    id: OPUS.id,
    name: OPUS.name,
    calls: 40,
    inputTokens: 120_000,
    outputTokens: 9_000,
    cacheWriteTokens: 4_000,
    cacheReadTokens: 80_000,
    costUsd: 3.4,
    callsWithoutCost: 0,
    ...changes,
  };
}

export function someCosts(changes: Partial<ChatCostsDto> = {}): ChatCostsDto {
  const december = aCostPeriod();
  return {
    from: '2026-01-01',
    to: '2026-12-31',
    by: 'Month',
    timeZone: 'Europe/Bucharest',
    total: december,
    periods: [december],
    currentMonth: {
      from: '2026-12-01',
      to: '2026-12-31',
      costUsd: 3.42,
      limitUsd: 10,
      reached: false,
    },
    models: [
      aModelCosts(),
      aModelCosts({
        ...SONNET,
        calls: 0,
        inputTokens: 0,
        outputTokens: 0,
        cacheWriteTokens: 0,
        cacheReadTokens: 0,
        costUsd: 0,
      }),
      aModelCosts({
        ...HAIKU,
        calls: 0,
        inputTokens: 0,
        outputTokens: 0,
        cacheWriteTokens: 0,
        cacheReadTokens: 0,
        costUsd: 0,
      }),
    ],
    ...changes,
  };
}
