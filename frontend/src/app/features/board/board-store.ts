import { HttpErrorResponse } from '@angular/common/http';
import {
  DestroyRef,
  Injectable,
  computed,
  effect,
  inject,
  resource,
  signal,
  untracked,
} from '@angular/core';
import { Observable, firstValueFrom } from 'rxjs';
import { AuthStore } from '../../core/auth/auth-store';
import { PERMISSIONS } from '../../core/auth/permissions';
import { ProjectMessage, TaskMessage, TaskMovedMessage } from '../../core/realtime/models';
import { Realtime } from '../../core/realtime/realtime';
import { problemIn } from '../../shared/models/problem-details';
import { BoardApi } from './board-api';
import { cardsIn, goesBack, moveCard, placeColumn } from './board-moves';
import { BoardColumnDto, BoardDto, BoardMemberDto, BoardTaskDto, MoveAnswers } from './models';

export type BoardState = 'loading' | 'ready' | 'error';

/** How a move of a column ended: Column.CrossesInProgress is the page's to say (docs/UI_UX_SPEC.md §7.4). */
export type ColumnMove = 'moved' | 'crossesInProgress' | 'refused';
/** reservedName: a 400 on name, which the field says under it (docs/UI_UX_SPEC.md §7.4, group 24). */
export type ColumnNaming = 'saved' | 'reservedName' | 'refused';

/** What the field of a column's name says under it at a 400 on name (docs/UI_UX_SPEC.md §7.4). */
export function reservedColumnName(): string {
  return $localize`Backlog, În lucru, În pauză, Gata și Arhivate sunt numele board-ului; alege altul.`;
}

/**
 * The board of the project on screen (docs/SPEC.md §6.2, §6.3). The reads are resources of the
 * project's id; a move changes the cards at once and asks the API after, putting the card back
 * where it was when the API refuses, and reading the board again then, since someone else may have
 * moved things. errorInterceptor has said why by then. One per board page, which provides it.
 *
 * What others change comes from the hub (docs/SPEC.md §9): a move of theirs moves the card here, which
 * the page animates, and the rest makes the board read itself again, quietly; either way the card pulses
 * once (docs/UI_UX_SPEC.md §7.4). What this tab did comes back with its own connection id, and is ignored.
 * While a card is in hand, a move of this tab's waits for the API, or the first read is on its way, what
 * others did waits too, and the board reads itself once after, so nothing moves under the cursor and no
 * read from before a move puts a card back.
 */
@Injectable()
export class BoardStore {
  private readonly api = inject(BoardApi);
  private readonly auth = inject(AuthStore);
  private readonly realtime = inject(Realtime);
  private readonly projectId = signal<string | undefined>(undefined);
  private readonly pulsed = signal<ReadonlyMap<string, number>>(new Map());
  private held = false;
  private moving = 0;
  private stale = false;
  private animate: (taskId: string, change: () => void) => void = (_, change) => {
    change();
  };

  private readonly loaded = resource({
    params: () => this.projectId(),
    loader: ({ params }) => firstValueFrom(this.api.board(params)),
  });
  private readonly people = resource({
    params: () => this.projectId(),
    loader: ({ params }) => firstValueFrom(this.api.members(params)),
  });

  /** Kept while the board is read again, so the cards don't blink. */
  readonly board = computed<BoardDto | null>(() =>
    this.loaded.hasValue() ? this.loaded.value() : null,
  );
  readonly state = computed<BoardState>(() => {
    if (this.board()) {
      return 'ready';
    }
    return this.loaded.status() === 'error' ? 'error' : 'loading';
  });
  readonly columns = computed<BoardColumnDto[]>(() =>
    [...(this.board()?.columns ?? [])].sort((a, b) => a.position - b.position),
  );
  /** The cards of each column, from the top. */
  readonly cardsByColumn = computed(() => {
    const tasks = this.board()?.tasks ?? [];
    return new Map(this.columns().map((column) => [column.id, cardsIn(tasks, column.id)]));
  });
  readonly canMove = computed(() => this.board()?.canMove ?? false);
  /** An owner, projects.manage or a member with columns.manage changes the columns (docs/SPEC.md §4.4, group 23). */
  readonly canManageColumns = computed(() => this.board()?.canManageColumns ?? false);
  /** The project's archived tasks, which Arhivate's band shows (docs/UI_UX_SPEC.md §7.4, group 23). */
  readonly archivedCount = computed(() => this.board()?.archivedCount ?? 0);
  /** tasks.archive in the token: the column Arhivate (docs/SPEC.md §4.4). */
  readonly canSeeArchived = computed(() => this.board()?.canSeeArchived ?? false);
  /** tasks.create from the token, and a real membership of an open project (docs/SPEC.md §4.4). */
  readonly canCreate = computed(() => this.canMove() && this.auth.has(PERMISSIONS.tasksCreate));
  readonly members = computed<BoardMemberDto[]>(() =>
    this.people.hasValue() ? this.people.value() : [],
  );
  /** How many times others changed each card, so it pulses once for each (docs/UI_UX_SPEC.md §7.4). */
  readonly pulses = this.pulsed.asReadonly();

  constructor() {
    const stopListening = [
      this.realtime.on('TaskMoved', (message) => {
        this.heardMove(message);
      }),
      this.realtime.on('TaskCreated', (message) => {
        this.heardChange(message, true);
      }),
      this.realtime.on('TaskUpdated', (message) => {
        this.heardChange(message, true);
      }),
      this.realtime.on('TaskRestored', (message) => {
        this.heardChange(message, true);
      }),
      this.realtime.on('TaskArchived', (message) => {
        this.heardChange(message, false);
      }),
      this.realtime.on('CommentAdded', (message) => {
        this.heardChange(message, true);
      }),
      // A column added, renamed, moved or deleted elsewhere (docs/SPEC.md §9, group 23).
      this.realtime.on('ColumnsChanged', (message) => {
        if (this.concerns(message)) {
          this.readAgain();
        }
      }),
      // Whatever happened while the connection was away went unheard.
      this.realtime.onReconnected(() => {
        this.readAgain();
      }),
    ];
    // A read that answered: what was heard while it was on its way gets read now.
    effect(() => {
      if (this.loaded.status() === 'resolved') {
        untracked(() => {
          this.settle();
        });
      }
    });
    inject(DestroyRef).onDestroy(() => {
      for (const stop of stopListening) {
        stop();
      }
      const projectId = untracked(this.projectId);
      if (projectId !== undefined) {
        void this.realtime.leave(projectId);
      }
    });
  }

  open(projectId: string): void {
    const before = untracked(this.projectId);
    if (before === projectId) {
      return;
    }
    if (before !== undefined) {
      void this.realtime.leave(before);
    }
    this.projectId.set(projectId);
    void this.realtime.join(projectId);
  }

  reload(): void {
    this.readAgain();
  }

  /** The page draws a move of others: it measures the card, lets the change happen, then animates it. */
  animateMovesWith(animate: (taskId: string, change: () => void) => void): void {
    this.animate = animate;
  }

  /** A card picked up, by the mouse or the keyboard: the cards stay still under it. */
  hold(): void {
    this.held = true;
  }

  /** Let go. A drop asks for its move in the same turn, so the board reads itself only after that. */
  release(): void {
    queueMicrotask(() => {
      this.held = false;
      this.settle();
    });
  }

  cardsIn(columnId: string): BoardTaskDto[] {
    return this.cardsByColumn().get(columnId) ?? [];
  }

  /**
   * True once the API took the move; false when it refused it, or the person gave up what the move asked
   * for, the card being back in its place. The card waits in its new place while ask waits for an answer
   * (docs/UI_UX_SPEC.md §7.4), the board keeping still meanwhile, then shows what the answer gave it.
   */
  async moveTask(
    taskId: string,
    columnId: string,
    position: number,
    ask?: () => Promise<MoveAnswers | null>,
  ): Promise<boolean> {
    const before = this.board();
    const moving = before?.tasks.find((task) => task.id === taskId);
    if (!before || !moving || !before.canMove) {
      return false;
    }
    if (moving.columnId === columnId && moving.position === position) {
      return true;
    }

    this.moving++;
    // A read on its way may answer from before this move: the board reads itself once more after it.
    if (untracked(this.loaded.isLoading)) {
      this.stale = true;
    }
    this.change((board) =>
      moveCard(board.tasks, board.columns, taskId, columnId, position, new Date()),
    );
    try {
      const answers = ask ? await ask() : undefined;
      if (answers === null) {
        this.change((board) => this.putBack(board, moving));
        return false;
      }
      if (answers) {
        this.change((board) => this.withAnswers(board, taskId, columnId, answers));
      }
      await firstValueFrom(
        answers
          ? this.api.move(taskId, columnId, position, answers)
          : this.api.move(taskId, columnId, position),
      );
      return true;
    } catch {
      // Back to where it was, among whatever else moved meanwhile, then the board as the API has it.
      this.change((board) => this.putBack(board, moving));
      this.reload();
      return false;
    } finally {
      this.moving--;
      this.settle();
    }
  }

  /** At the end of the column; the board is read again, so the card comes as the API made it. */
  async createTask(columnId: string, title: string): Promise<string | null> {
    const board = this.board();
    if (!board || !this.canCreate()) {
      return null;
    }
    try {
      const created = await firstValueFrom(this.api.create(board.projectId, columnId, title));
      this.reload();
      return created.key;
    } catch {
      return null;
    }
  }

  /**
   * The columns (docs/UI_UX_SPEC.md §7.4), for canManageColumns. Each answers saved once the API took
   * it; refused, errorInterceptor says why and the board is read again to be sure, while a 400 on name,
   * which changed nothing, is the field's to say (reservedName).
   */
  addColumn(name: string): Promise<ColumnNaming> {
    return this.changeColumns((board) => this.api.addColumn(board.projectId, name), true);
  }

  renameColumn(column: BoardColumnDto, name: string): Promise<ColumnNaming> {
    return this.changeColumns(
      (board) => this.api.updateColumn(board.projectId, column.id, name),
      false,
      (saved) => {
        this.placeColumns((columns) =>
          columns.map((found) => (found.id === saved.id ? saved : found)),
        );
      },
    );
  }

  /**
   * The column takes its new place at once (docs/UI_UX_SPEC.md §7.4, group 23), then the order the API
   * answers; refused, it goes back and the board is read again, and Column.CrossesInProgress, which the
   * page says in a dialog, answers crossesInProgress.
   */
  async moveColumn(column: BoardColumnDto, position: number): Promise<ColumnMove> {
    const board = this.board();
    if (!board?.canManageColumns) {
      return 'refused';
    }
    const before = board.columns;
    this.placeColumns((columns) => placeColumn(columns, column.id, position));
    // What others change waits, as for a move of a card: a read from before the move would put it back.
    this.moving++;
    try {
      const columns = await firstValueFrom(
        this.api.moveColumn(board.projectId, column.id, position),
      );
      this.placeColumns(() => columns);
      return 'moved';
    } catch (error) {
      this.placeColumns(() => before);
      this.reload();
      const problem = error instanceof HttpErrorResponse ? problemIn(error) : null;
      return problem?.code === 'Column.CrossesInProgress' ? 'crossesInProgress' : 'refused';
    } finally {
      this.moving--;
      this.settle();
    }
  }

  async deleteColumn(column: BoardColumnDto): Promise<boolean> {
    const answer = await this.changeColumns(
      (board) => this.api.deleteColumn(board.projectId, column.id),
      true,
    );
    return answer === 'saved';
  }

  private async changeColumns<T>(
    call: (board: BoardDto) => Observable<T>,
    readAgain: boolean,
    apply?: (saved: T) => void,
  ): Promise<ColumnNaming> {
    const board = this.board();
    if (!board?.canManageColumns) {
      return 'refused';
    }
    try {
      const saved = await firstValueFrom(call(board), { defaultValue: undefined as T });
      apply?.(saved);
      if (readAgain) {
        this.reload();
      }
      return 'saved';
    } catch (error) {
      if (error instanceof HttpErrorResponse && problemIn(error)?.errors?.['name']) {
        return 'reservedName';
      }
      this.reload();
      return 'refused';
    }
  }

  private placeColumns(columns: (current: BoardColumnDto[]) => BoardColumnDto[]): void {
    const board = this.board();
    if (board) {
      this.loaded.value.set({ ...board, columns: columns(board.columns) });
    }
  }

  /** Now, or once nothing is in the way: a card in hand, a move of this tab's, the first read. */
  private readAgain(): void {
    const status = untracked(this.loaded.status);
    if (status === 'idle') {
      return;
    }
    if (this.held || this.moving > 0 || status === 'loading') {
      this.stale = true;
      return;
    }
    this.stale = false;
    this.loaded.reload();
  }

  private settle(): void {
    if (this.stale) {
      this.readAgain();
    }
  }

  /**
   * Of this project, and not what this tab did, which it shows already. Every event tells the project
   * which connection made it, so anyone could send this tab's id: only the signed-in user's own change
   * from this tab is ignored, byUserId coming from the API's token, not from a header.
   */
  private concerns(message: ProjectMessage): boolean {
    const fromThisTab =
      message.originConnectionId !== null &&
      message.originConnectionId === this.realtime.connectionId() &&
      message.byUserId === this.auth.user()?.id;
    return message.projectId === untracked(this.projectId) && !fromThisTab;
  }

  private heardMove(message: TaskMovedMessage): void {
    if (!this.concerns(message)) {
      return;
    }
    this.pulse(message.taskId);
    const before = this.board()?.tasks.find((task) => task.id === message.taskId);
    if (!before || this.held || this.moving > 0 || untracked(this.loaded.isLoading)) {
      this.readAgain();
      return;
    }
    this.animate(message.taskId, () => {
      this.change((board) =>
        moveCard(
          board.tasks,
          board.columns,
          message.taskId,
          message.columnId,
          message.position,
          new Date(),
        ),
      );
    });
    // The message has no reason (docs/SPEC.md §9): a card paused or sent back before În lucru elsewhere
    // comes with the board (group 32).
    if (
      this.columns().find((column) => column.id === message.columnId)?.kind === 'Paused' ||
      goesBack(this.columns(), before.columnId, message.columnId)
    ) {
      this.readAgain();
    }
  }

  private heardChange(message: TaskMessage, pulses: boolean): void {
    if (!this.concerns(message)) {
      return;
    }
    if (pulses) {
      this.pulse(message.taskId);
    }
    this.readAgain();
  }

  private pulse(taskId: string): void {
    this.pulsed.update((pulses) => new Map(pulses).set(taskId, (pulses.get(taskId) ?? 0) + 1));
  }

  /** The card back in its place, among whatever else moved meanwhile, as it was before its move. */
  private putBack(board: BoardDto, moving: BoardTaskDto): BoardTaskDto[] {
    if (!board.tasks.some((task) => task.id === moving.id)) {
      return board.tasks;
    }
    const { completedAt, estimatedMinutes, pauseReason, returnReason, isWorking } = moving;
    return moveCard(
      board.tasks,
      board.columns,
      moving.id,
      moving.columnId,
      moving.position,
      new Date(),
    ).map((task) =>
      task.id === moving.id
        ? { ...task, completedAt, estimatedMinutes, pauseReason, returnReason, isWorking }
        : task,
    );
  }

  private withAnswers(
    board: BoardDto,
    taskId: string,
    columnId: string,
    answers: MoveAnswers,
  ): BoardTaskDto[] {
    const kind = board.columns.find((column) => column.id === columnId)?.kind;
    return board.tasks.map((task) =>
      task.id === taskId
        ? {
            ...task,
            estimatedMinutes: answers.estimatedMinutes ?? task.estimatedMinutes,
            isWorking: kind === 'InProgress',
            pauseReason: kind === 'Paused' ? (answers.pauseReason ?? task.pauseReason) : null,
            returnReason: answers.returnReason ?? null,
          }
        : task,
    );
  }

  private change(tasks: (board: BoardDto) => BoardTaskDto[]): void {
    const board = this.board();
    if (board) {
      this.loaded.value.set({ ...board, tasks: tasks(board) });
    }
  }
}
