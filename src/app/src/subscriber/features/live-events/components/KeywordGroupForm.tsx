import { Field, FieldArray } from 'formik';
import React from 'react';
import { FaPlus, FaTrash } from 'react-icons/fa';

import { defaultKeywordColor, FormikText, ILiveKeywordGroupModel } from '@/shared';
import { Action } from '@/subscriber/components/action';
import { Button } from '@/subscriber/components/button';
import { FormikForm } from '@/subscriber/components/formik';

export interface IKeywordGroupFormProps {
  group: ILiveKeywordGroupModel;
  onSave: (group: ILiveKeywordGroupModel) => Promise<void>;
  onCancel: () => void;
}

/** Edit a keyword group's name, highlight color and keywords; each keyword is its own row. */
export const KeywordGroupForm: React.FC<IKeywordGroupFormProps> = ({ group, onSave, onCancel }) => {
  return (
    <FormikForm
      loading={false}
      initialValues={{
        ...group,
        color: group.color || defaultKeywordColor,
        keywords: group.keywords.length ? group.keywords : [''],
      }}
      validate={(values: ILiveKeywordGroupModel) => {
        const errors: Record<string, string> = {};
        if (!values.name.trim()) errors.name = 'A name is required';
        if (!values.keywords.some((k) => k.trim())) errors.keywords = 'Add at least one keyword';
        return errors;
      }}
      onSubmit={async (values: ILiveKeywordGroupModel, { setSubmitting }) => {
        await onSave({
          ...values,
          keywords: values.keywords.map((k) => k.trim()).filter((k) => k),
        });
        setSubmitting(false);
      }}
    >
      {({ values, errors, isSubmitting }) => (
        <div className="keyword-form">
          <FormikText name="name" label="Group name" required />
          <div className="color-field">
            <label htmlFor="keyword-group-color" className="field-label">
              Highlight color
            </label>
            <Field id="keyword-group-color" type="color" name="color" />
            <span className="hint">Keywords are highlighted in this color in transcripts.</span>
          </div>
          <label className="field-label">Keywords and phrases</label>
          <p className="hint">
            Any one of them in the transcript sends the alert. Whole words only; capitals, accents
            and punctuation are ignored.
          </p>
          <FieldArray name="keywords">
            {(helpers) => (
              <div className="keyword-rows">
                {values.keywords.map((_, index) => (
                  <div key={index} className="field-row">
                    <FormikText
                      name={`keywords.${index}`}
                      aria-label={`Keyword ${index + 1}`}
                      placeholder="e.g. carbon tax"
                    />
                    <Action
                      icon={<FaTrash />}
                      title="Remove keyword"
                      disabled={values.keywords.length === 1}
                      onClick={() => helpers.remove(index)}
                    />
                  </div>
                ))}
                {typeof errors.keywords === 'string' && (
                  <div className="error">{errors.keywords}</div>
                )}
                <Button variant="secondary" onClick={() => helpers.push('')}>
                  <FaPlus /> Add keyword
                </Button>
              </div>
            )}
          </FieldArray>
          <div className="form-actions">
            <Button type="submit" disabled={isSubmitting}>
              Save
            </Button>
            <Button variant="secondary" onClick={onCancel}>
              Cancel
            </Button>
          </div>
        </div>
      )}
    </FormikForm>
  );
};
