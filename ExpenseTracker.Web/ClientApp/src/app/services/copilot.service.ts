import { HttpClient } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../environment';

export interface ChatMessage {
  id: string;
  role: 'user' | 'assistant' | 'error';
  content: string;
  timestamp: Date;
}

export interface CopilotChatRequest {
  message: string;
  history?: Array<{ role: string; content: string }>;
}

export interface CopilotChatResponse {
  success: boolean;
  reply: string;
  error?: string;
}

@Injectable({
  providedIn: 'root',
})
export class CopilotService {
  private readonly endpoint = `${environment.api}/api/copilot/chat`;

  messages: ChatMessage[] = [];
  draftInput = '';
  activeTab: 'copilot' | 'manual' = 'copilot';
  isLoading = false;

  constructor(private readonly http: HttpClient) {}

  chat(request: CopilotChatRequest): Observable<CopilotChatResponse> {
    return this.http.post<CopilotChatResponse>(this.endpoint, request);
  }
}
