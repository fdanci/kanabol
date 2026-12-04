/**
 * The chat's answers, as the API gives them (docs/SPEC.md §20.4, §21.6, §23.1 and §23.4). Dates are ISO strings;
 * a DateOnly is "2026-12-05". The money is only in ChatCostsDto, for chat.costs (§23.2).
 */

/** Whether the chat takes questions now (§24.2): off first, and the limit only with the chat on. */
export interface ChatStatusDto {
  enabled: boolean;
  monthlyLimitReached: boolean;
}

/** How an answer ended (§20.4): only Answered and CutShort have a text. */
export type ChatOutcome = 'Answered' | 'CutShort' | 'RoundLimit' | 'Refused';

/** A task the answer names among those a tool of the question gave back: the application sets them. */
export interface ChatSourceDto {
  id: string;
  key: string;
  title: string;
  projectId: string;
  projectKey: string;
  projectName: string;
  archived: boolean;
}

/** One search the model asked for, with its filters; the period is whole days, on the date `date` names. */
export interface ChatSearchDto {
  query: string;
  project: string | null;
  person: string | null;
  from: string | null;
  to: string | null;
  date: 'Created' | 'Completed';
  includeArchived: boolean;
  found: number;
}

/** The report of the figures (§21.1), or tasks_now, the count of the tasks as they are, with no period. */
export type ChatFiguresKind = 'completed' | 'cycle_time' | 'deadlines' | 'work_time' | 'tasks_now';

/** The figures one call got, with their filters; `by` is the step of the series, null without one. */
export interface ChatFiguresDto {
  kind: ChatFiguresKind;
  project: string | null;
  person: string | null;
  from: string | null;
  to: string | null;
  by: 'Week' | 'Month' | null;
}

/** The searches' texts, and what the chat model read and wrote over all its rounds. */
export interface ChatTokensDto {
  search: number;
  input: number;
  output: number;
}

/** POST /api/chat/answers: what the page sends, nothing more (§24.9). */
export interface AskChatRequest {
  question: string;
  includeArchived: boolean;
  conversationId?: string;
}

/** The answer, with the conversation the question was saved in. */
export interface ChatAnswerDto {
  text: string;
  outcome: ChatOutcome;
  sources: ChatSourceDto[];
  searches: ChatSearchDto[];
  figures: ChatFiguresDto[];
  tokens: ChatTokensDto;
  conversationId: string;
}

/** A saved question, as its asker got it. */
export interface ChatQuestionDto {
  id: string;
  question: string;
  includeArchived: boolean;
  text: string;
  outcome: ChatOutcome;
  sources: ChatSourceDto[];
  searches: ChatSearchDto[];
  figures: ChatFiguresDto[];
  tokens: ChatTokensDto;
  askedAt: string;
}

/** A row of the list of conversations. */
export interface ChatConversationSummaryDto {
  id: string;
  title: string;
  startedAt: string;
  lastAskedAt: string;
  questionCount: number;
}

/** One of the caller's conversations, its questions in the order they were asked. */
export interface ChatConversationDto {
  id: string;
  title: string;
  startedAt: string;
  lastAskedAt: string;
  questions: ChatQuestionDto[];
}

export type ChatCostStep = 'Month' | 'Day';

/** The chat model's calls of a period: its tokens apart by price, as the provider's console shows them. */
export interface ChatModelCallsDto {
  calls: number;
  inputTokens: number;
  outputTokens: number;
  cacheWriteTokens: number;
  cacheReadTokens: number;
  costUsd: number;
  callsWithoutCost: number;
}

/** The embedding model's calls of a period, for one purpose: a search, or a task's vector. */
export interface EmbeddingModelCallsDto {
  calls: number;
  tokens: number;
  costUsd: number;
  callsWithoutCost: number;
}

export interface ChatCostPeriodDto {
  from: string;
  to: string;
  chat: ChatModelCallsDto;
  search: EmbeddingModelCallsDto;
  vectorization: EmbeddingModelCallsDto;
  costUsd: number;
  callsWithoutCost: number;
}

/** This month against the limit, whatever the period; `limitUsd` is null when no limit is set. */
export interface ChatCostMonthDto {
  from: string;
  to: string;
  costUsd: number;
  limitUsd: number | null;
  reached: boolean;
}

/** GET /api/chat/costs (§23.4), for chat.costs. */
export interface ChatCostsDto {
  from: string;
  to: string;
  by: ChatCostStep;
  timeZone: string;
  total: ChatCostPeriodDto;
  periods: ChatCostPeriodDto[];
  currentMonth: ChatCostMonthDto;
}
