import { useFormikContext } from 'formik';
import { noop } from 'lodash';
import React from 'react';

import { useAVOverviewTemplates, useNotifications, useReports } from '@/editor/store/hooks/admin';
import {
  AVOverviewTemplateTypeName,
  Col,
  FieldSize,
  FormikCheckbox,
  FormikDatePicker,
  FormikSelect,
  FormikText,
  FormikTextArea,
  getEnumStringOptions,
  OptionItem,
  ProductTypeName,
  Row,
  Show,
  type IOptionItem,
  type IProductModel,
} from '@/shared';
import { dayjs } from '@/shared/utils/date';

/**
 * The page used to view and edit reports.
 * @returns Component.
 */
export const ProductDetailsForm: React.FC = () => {
  const { values, initialValues, setFieldValue } = useFormikContext<IProductModel>();

  const [, { findNotifications }] = useNotifications();
  const [, { findAllReportsHeadersOnly }] = useReports();
  const [{ findAllAVOverview }] = useAVOverviewTemplates();
  const [targetProductOptions, setTargetProductOptions] = React.useState<IOptionItem[]>([]);

  const targetRequest = React.useRef(0);

  const targetLocked = initialValues.subscribers.length > 0 || values.subscribers.length > 0;

  const productTypeOptions = getEnumStringOptions(ProductTypeName);

  const getTargetProducts = React.useCallback(
    (productType: ProductTypeName) => {
      const request = ++targetRequest.current;
      if (productType === ProductTypeName.Report) {
        findAllReportsHeadersOnly().then((data) => {
          if (request !== targetRequest.current) return;
          setTargetProductOptions(
            data.map((s) => new OptionItem(`${s.name} - [${s.owner?.displayName}]`, s.id)),
          );
        });
      } else if (productType === ProductTypeName.Notification) {
        findNotifications().then((data) => {
          if (request !== targetRequest.current) return;
          setTargetProductOptions(data.map((s) => new OptionItem(s.name, s.id)));
        });
      } else if (productType === ProductTypeName.EveningOverview) {
        findAllAVOverview().then((data) => {
          if (request !== targetRequest.current) return;
          setTargetProductOptions(
            data.map(
              (s) =>
                new OptionItem(
                  s.templateType,
                  s.templateType === AVOverviewTemplateTypeName.Weekday ? 0 : 1,
                ),
            ),
          );
        });
      }
    },
    [findNotifications, findAllReportsHeadersOnly, findAllAVOverview],
  );

  React.useEffect(() => {
    if (values?.productType) {
      getTargetProducts(values.productType);
    }
    // Only update when the product type changes.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [values.productType]);

  return (
    <>
      <Col className="form-inputs">
        <FormikText name="name" label="Name" placeholder="Enter unique product name" required />
        <FormikTextArea name="description" label="Description" />
        <FormikSelect
          name="productType"
          label="Product Type"
          aria-label="Product Type"
          required
          options={productTypeOptions}
          value={productTypeOptions.find((o) => o.value === values.productType)}
          isDisabled={targetLocked}
          onChange={() => {
            setTargetProductOptions([]);
            void setFieldValue('targetProductId', -1);
          }}
          isClearable={false}
        />
        <Show visible={targetLocked}>
          <p>Product Type and Target Product cannot be changed once subscribers have been added.</p>
        </Show>
        <>
          <FormikSelect
            name="targetProductId"
            label="Target Product"
            aria-label="Target Product"
            required
            isDisabled={targetLocked}
            options={targetProductOptions}
            value={targetProductOptions.find((o) => o.value === values.targetProductId) || ''}
            onChange={(e: any) => {
              setFieldValue('targetProductId', e.value);
            }}
            isClearable={false}
          />
        </>
        <Row className="field-row" gap="1rem">
          <FormikText
            width={FieldSize.Tiny}
            name="sortOrder"
            label="Sort Order"
            type="number"
            className="sort-order"
          />
          <FormikCheckbox label="Is Enabled" name="isEnabled" />
        </Row>
        <Row className="field-row" gap="1rem">
          <FormikCheckbox
            label="Is Public"
            name="isPublic"
            tooltip="A public report will show up in the list for ALL subscribers to see and request access
            to."
          />
        </Row>
        <hr />
        <Row gap="1rem">
          <Col>
            <Show visible={!!values.id}>
              <Row gap="1rem">
                <FormikText width={FieldSize.Small} disabled name="updatedBy" label="Updated By" />
                <FormikDatePicker
                  selectedDate={values.updatedOn ? dayjs(values.updatedOn).toString() : undefined}
                  onChange={noop}
                  name="updatedOn"
                  label="Updated On"
                  disabled
                  width={FieldSize.Small}
                />
              </Row>
              <Row gap="1rem">
                <FormikText width={FieldSize.Small} disabled name="createdBy" label="Created By" />
                <FormikDatePicker
                  selectedDate={values.createdOn ? dayjs(values.createdOn).toString() : undefined}
                  onChange={noop}
                  name="createdOn"
                  label="Created On"
                  disabled
                  width={FieldSize.Small}
                />
              </Row>
            </Show>
          </Col>
        </Row>
      </Col>
    </>
  );
};
