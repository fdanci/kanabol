import { ProblemDetails } from '../../shared/models/problem-details';

/**
 * The chat's answers, as the API gives them (docs/SPEC.md §20.4, §21.6, §23.1, §23.4 and §25). Dates are ISO strings;
 * a DateOnly is "2026-12-05". The money is only in ChatCostsDto, for chat.costs (§23.2).
 */

/**
 * A chat model as the pages name it (§25.4): the provider's id and the name of the server's list, such as
 * "Sonnet 5.5"; a model no longer in the list has no name, and the page shows its id. No price.
 */
export interface ChatModelDto {
  id: string;
  name: string | null;
}

/**
 * Whether the chat takes questions now (§24.2): off first, and the limit only with the chat on. With it on, the
 * models a new conversation can take, in the server's order, and the default one's id (§25.5), and whether the
 * search reads the tasks' files too (§26.6).
 */
export interface ChatStatusDto {
  enabled: boolean;
  monthlyLimitReached: boolean;
  models: ChatModelDto[];
  defaultModel: string | null;
  filesInSearch: boolean;
}

/**
 * How an answer ended (§20.4): Answered and CutShort have a text, and Stopped, from group 35, the text that came
 * before the stop, maybe none (§28.3).
 */
export type ChatOutcome = 'Answered' | 'CutShort' | 'RoundLimit' | 'Refused' | 'Stopped';

/**
 * Where the searches found a task when not by its own title and description (§26.6): a comment, with its author and
 * date, or a file, with its name. Never the text.
 */
export interface ChatFoundInDto {
  kind: 'Comment' | 'File';
  author: string | null;
  at: string | null;
  fileName: string | null;
}

/** A task the answer names among those a tool of the question gave back: the application sets them. */
export interface ChatSourceDto {
  id: string;
  key: string;
  title: string;
  projectId: string;
  projectKey: string;
  projectName: string;
  archived: boolean;
  /** Null when found by its own text or given by get_task or a report; missing before group 30. */
  foundIn?: ChatFoundInDto | null;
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
  /** How many of those found came from a comment, and from a file (§26.6); missing before group 30. */
  inComments?: number;
  inFiles?: number;
}

/**
 * The report of the figures (§21.1), tasks_now, the count of the tasks as they are, with no period, or duration, a
 * task's duration from the finished ones like it (§27.5).
 */
export type ChatFiguresKind =
  'completed' | 'cycle_time' | 'deadlines' | 'work_time' | 'tasks_now' | 'duration';

/**
 * The figures one call got, with their filters; `by` is the step of the series, null without one. A duration has
 * none of them, but the key asked (`task`) or the text the model wrote (`text`), and how many similar tasks were
 * found (`similar`); null for the other kinds, and missing before group 34.
 */
export interface ChatFiguresDto {
  kind: ChatFiguresKind;
  project: string | null;
  person: string | null;
  from: string | null;
  to: string | null;
  by: 'Week' | 'Month' | null;
  task?: string | null;
  text?: string | null;
  similar?: number | null;
}

/** The searches' texts, and what the chat model read and wrote over all its rounds. */
export interface ChatTokensDto {
  search: number;
  input: number;
  output: number;
}

/** POST /api/chat/answers: what the page sends, nothing more (§24.9); a model only for a new conversation (§25.4). */
export interface AskChatRequest {
  question: string;
  includeArchived: boolean;
  conversationId?: string;
  model?: string;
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
  model: ChatModelDto;
}

/**
 * What the answer that flows sends, event by event (§28.6): its id, for the stop; each piece of its text, with the
 * names; a reset, when the text so far isn't the answer since the model asked for tools after it; and at the end
 * either the whole answer or the failure, as the ProblemDetails its status would have had.
 */
export type ChatAnswerEvent =
  | { kind: 'started'; answerId: string }
  | { kind: 'text'; text: string }
  | { kind: 'reset' }
  | { kind: 'answer'; answer: ChatAnswerDto }
  | { kind: 'error'; problem: ProblemDetails };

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
  /** The model that answered; none before group 33. */
  model: ChatModelDto | null;
}

/** A row of the list of conversations. */
export interface ChatConversationSummaryDto {
  id: string;
  title: string;
  startedAt: string;
  lastAskedAt: string;
  questionCount: number;
}

/** One of the caller's conversations, its questions in the order they were asked, and its model, none before group 33. */
export interface ChatConversationDto {
  id: string;
  title: string;
  startedAt: string;
  lastAskedAt: string;
  questions: ChatQuestionDto[];
  model: ChatModelDto | null;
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

/**
 * The chat's calls of one model over the whole period (§25.6): every model of the server's list, those without
 * calls too, then those outside it, without a name. The tokens and the cost as in ChatModelCallsDto.
 */
export interface ChatModelCostsDto {
  id: string;
  name: string | null;
  calls: number;
  inputTokens: number;
  outputTokens: number;
  cacheWriteTokens: number;
  cacheReadTokens: number;
  costUsd: number;
  callsWithoutCost: number;
}

/** GET /api/chat/costs (§23.4), for chat.costs; models adds up the chat by model, the most expensive first (§25.6). */
export interface ChatCostsDto {
  from: string;
  to: string;
  by: ChatCostStep;
  timeZone: string;
  total: ChatCostPeriodDto;
  periods: ChatCostPeriodDto[];
  currentMonth: ChatCostMonthDto;
  models: ChatModelCostsDto[];
}
