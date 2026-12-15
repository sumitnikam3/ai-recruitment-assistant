import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, catchError, throwError, timeout } from 'rxjs';

/** Local API when running on localhost, otherwise the deployed Render API. */
export const API_BASE =
  ['localhost', '127.0.0.1'].includes(location.hostname)
    ? 'http://localhost:5000'
    : 'https://recruitai-api-1oxi.onrender.com';

export interface MatchAnalysis {
  candidateName: string;
  score: number;
  summary: string;
  strengths: string[];
  gaps: string[];
  interviewQuestions: string[];
}

export interface Job {
  id: string;
  title: string;
  description: string;
  isSample: boolean;
  candidateCount: number;
  expiresAt: string | null;
}

export interface Candidate {
  id: string;
  name: string;
  fileName: string;
  preview: string;
  analysis: MatchAnalysis | null;
}

export interface RankedCandidate {
  rank: number;
  id: string;
  name: string;
  fileName: string;
  semanticMatch: number;
  aiScore: number | null;
  analysis: MatchAnalysis | null;
}

export interface RankResult { candidates: RankedCandidate[]; notice: string | null; }
export interface UploadResult { added: Candidate[]; errors: string[]; }
export interface AskResult { answer: string; sources: string[]; }

@Injectable({ providedIn: 'root' })
export class ApiService {
  private http = inject(HttpClient);

  health(): Observable<unknown> {
    return this.http.get(`${API_BASE}/health`).pipe(timeout(90_000));
  }

  samples(): Observable<Job[]> { return this.wrap(this.http.get<Job[]>(`${API_BASE}/api/jobs/samples`)); }
  job(id: string): Observable<Job> { return this.wrap(this.http.get<Job>(`${API_BASE}/api/jobs/${id}`)); }

  createJob(title: string, description: string): Observable<Job> {
    return this.wrap(this.http.post<Job>(`${API_BASE}/api/jobs`, { title, description }));
  }

  candidates(jobId: string): Observable<Candidate[]> {
    return this.wrap(this.http.get<Candidate[]>(`${API_BASE}/api/jobs/${jobId}/candidates`));
  }

  upload(jobId: string, files: File[]): Observable<UploadResult> {
    const form = new FormData();
    files.forEach(f => form.append('files', f, f.name));
    return this.wrap(this.http.post<UploadResult>(`${API_BASE}/api/jobs/${jobId}/candidates/upload`, form));
  }

  addText(jobId: string, name: string, resumeText: string): Observable<Candidate> {
    return this.wrap(this.http.post<Candidate>(`${API_BASE}/api/jobs/${jobId}/candidates`, { name, resumeText }));
  }

  deleteCandidate(jobId: string, id: string): Observable<unknown> {
    return this.wrap(this.http.delete(`${API_BASE}/api/jobs/${jobId}/candidates/${id}`));
  }

  rank(jobId: string): Observable<RankResult> {
    return this.wrap(this.http.post<RankResult>(`${API_BASE}/api/jobs/${jobId}/rank`, {}), 180_000);
  }

  ask(jobId: string, question: string): Observable<AskResult> {
    return this.wrap(this.http.post<AskResult>(`${API_BASE}/api/jobs/${jobId}/ask`, { question }), 90_000);
  }

  /** Converts HTTP errors into a readable message. */
  private wrap<T>(obs: Observable<T>, ms = 90_000): Observable<T> {
    return obs.pipe(
      timeout(ms),
      catchError((err: unknown) => {
        let message = 'Something went wrong. Please try again.';
        if (err instanceof HttpErrorResponse) {
          if (err.status === 0) message = 'Cannot reach the server. It may still be starting, please try again.';
          else if (err.status === 429) message = 'Too many requests. Please wait a minute.';
          else if (err.error?.error) message = err.error.error;
        } else if ((err as { name?: string })?.name === 'TimeoutError') {
          message = 'The server took too long. Please try again.';
        }
        return throwError(() => new Error(message));
      })
    );
  }
}
