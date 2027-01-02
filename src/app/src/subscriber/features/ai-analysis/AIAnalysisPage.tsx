import React from 'react';

import { BouncingSpinner, SafeHtml, Show, TextArea } from '@/shared';
import { Button } from '@/subscriber/components/button';
import { PageSection } from '@/subscriber/components/section';
import { useAI } from '@/subscriber/store/hooks/subscriber';

import * as styled from './styled';
import { formatAnswer } from './utils';

interface IChatMessage {
  role: 'user' | 'assistant';
  text: string;
}

/**
 * Ask the AI agent questions about the media coverage, as a conversation: each answer keeps the
 * Foundry response id, and the next question sends it back so the agent sees the earlier turns.
 */
export const AIAnalysisPage: React.FC = () => {
  const { analyze } = useAI();
  const [prompt, setPrompt] = React.useState('');
  const [messages, setMessages] = React.useState<IChatMessage[]>([]);
  const [responseId, setResponseId] = React.useState<string>();
  const [loading, setLoading] = React.useState(false);
  const threadRef = React.useRef<HTMLDivElement>(null);

  React.useEffect(() => {
    const thread = threadRef.current;
    if (thread) thread.scrollTop = thread.scrollHeight;
  }, [messages, loading]);

  const handleSubmit = async () => {
    const question = prompt.trim();
    if (!question || loading) return;
    setMessages((current) => [...current, { role: 'user', text: question }]);
    setPrompt('');
    try {
      setLoading(true);
      const result = await analyze({ prompt: question, previousResponseId: responseId });
      setMessages((current) => [...current, { role: 'assistant', text: result.text }]);
      setResponseId(result.responseId);
    } catch {
      // Error toast is handled by useAjaxWrapper → useToastError in DefaultLayout.
      // Put the question back so it can be sent again.
      setMessages((current) => current.slice(0, -1));
      setPrompt(question);
    } finally {
      setLoading(false);
    }
  };

  const handleNewConversation = () => {
    setMessages([]);
    setResponseId(undefined);
    setPrompt('');
  };

  return (
    <styled.AIAnalysisPage>
      <PageSection header="AI Analysis" includeHeaderIcon>
        <div className="chat">
          <div className="thread" ref={threadRef} aria-live="polite">
            <Show visible={!messages.length && !loading}>
              <div className="empty">
                Enter a question below. Answers are based on the media coverage, and you can ask
                follow-up questions.
              </div>
            </Show>
            {messages.map((message, index) =>
              message.role === 'user' ? (
                <div key={index} className="message user">
                  {message.text}
                </div>
              ) : (
                <SafeHtml
                  key={index}
                  className="message assistant"
                  html={formatAnswer(message.text)}
                  profile="article"
                />
              ),
            )}
            <Show visible={loading}>
              <div className="message assistant loading">
                <BouncingSpinner />
                <span>Searching the coverage...</span>
              </div>
            </Show>
          </div>
          <div className="composer">
            <TextArea
              name="prompt"
              aria-label="Question"
              rows={3}
              value={prompt}
              placeholder={
                messages.length
                  ? 'Ask a follow-up question...'
                  : 'Ask a question about the coverage...'
              }
              onChange={(e) => setPrompt(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === 'Enter' && !e.shiftKey) {
                  e.preventDefault();
                  handleSubmit();
                }
              }}
            />
            <div className="composer-actions">
              <Button
                variant="secondary"
                onClick={handleNewConversation}
                disabled={loading || !messages.length}
              >
                New conversation
              </Button>
              <Button onClick={handleSubmit} disabled={loading || !prompt.trim()}>
                {loading ? 'Asking...' : 'Ask'}
              </Button>
            </div>
          </div>
        </div>
      </PageSection>
    </styled.AIAnalysisPage>
  );
};
