import {
  ChatAnswerDto,
  ChatConversationDto,
  ChatConversationSummaryDto,
  ChatCostPeriodDto,
  ChatCostsDto,
  ChatQuestionDto,
  ChatSourceDto,
} from './models';

/** The chat's answers for the specs, each with what a test changes given by `changes`. */

export const CONVERSATION_ID = '0193a3c0-0000-7000-8000-000000000001';
export const OTHER_CONVERSATION_ID = '0193a3c0-0000-7000-8000-000000000002';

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
    ...changes,
  };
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
    ...changes,
  };
}
