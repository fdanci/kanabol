import { Routes } from '@angular/router';
import { ChatPage } from './chat-page';

/** /chat, for chat.use (docs/SPEC.md §24.1): app.routes.ts holds the permission. */
export const CHAT_ROUTES: Routes = [{ path: '', component: ChatPage }];
