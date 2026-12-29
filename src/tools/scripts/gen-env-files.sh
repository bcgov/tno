#!/bin/bash

echo ""
echo "*************************************"
echo "Setting up Docker Configuration Files"
echo "*************************************"

. ./src/tools/scripts/variables.sh

# Append KEY=VALUE to an existing .env file that has no KEY= line. Other lines are left as they are.
add_env_line() {
    local key="$1" value="$2" file="$3"
    [ -f "$file" ] || return 0
    if awk -v key="$key" 'index($0, key "=") == 1 {found=1; exit} END {exit !found}' "$file"; then
        return 0
    fi
    if [ -s "$file" ] && [ -n "$(tail -c 1 "$file")" ]; then
        echo "" >> "$file"
    fi
    echo "$key=$value" >> "$file"
    echo "$file: added $key"
}

###########################################################################
# TNO Configuration
###########################################################################

# Docker Compose
if test -f "./.env"; then
    echo "./.env exists"
else
echo \
"#############################
# Network
#############################

NGINX_HTTP_EDITOR_PORT=$portNginxEditor
NGINX_HTTP_SUBSCRIBER_PORT=$portNginxSubscriber
NGINX_HTTPS_PORT=$portNginxHttps

#############################
# Data Storage
#############################

DATABASE_PORT=$portDatabase

KEYCLOAK_HTTP_PORT=$portKeycloak
KEYCLOAK_HTTPS_PORT=$portKeycloakHttps

ELASTIC_HTTP_PORT=$portElastic
ELASTIC_COM_PORT=$portElasticCom

AZURE_BLOB_PORT=$portAzureBlob
AZURE_QUEUE_PORT=$portAzureQueue
AZURE_TABLE_PORT=$portAzureTable

ORACLE_DATABASE_PORT=$portOracleDatabase

#############################
# Applications
#############################

API_HTTP_PORT=$portApi
API_HTTPS_PORT=$portApiHttps

CHARTS_HTTP_PORT=$portChartsApi
CHARTS_HTTPS_PORT=$portChartsApiHttps

APP_EDITOR_HTTP_PORT=$portAppEditor
APP_EDITOR_HTTPS_PORT=$portAppEditorHttps

APP_SUBSCRIBER_HTTP_PORT=$portAppSubscriber
APP_SUBSCRIBER_HTTPS_PORT=$portAppSubscriberHttps

#############################
# Services
#############################

SYNDICATION_PORT=$portSyndication
FILE_PORT=$portFile
CONTENT_PORT=$portContent
CONTENTMIGRATION_PORT=$portContentMigration
INDEXING_PORT=$portIndexing
IMAGE_PORT=$portImage
TRANSCRIPTION_PORT=$portTranscription
AUTO_CLIPPER_PORT=$portAutoClipper
NOTIFICATION_PORT=$portNotification
REPORTING_PORT=$portReporting
FOLDER_COLLECTION_PORT=$portFolderCollection
FFMPEG_PORT=$portFFmpeg
SCHEDULER_PORT=$portScheduler
EVENTHANDER_PORT=$portEventHandler

#############################
# Kafka Configuration
#############################

KAFKA_BROKER_ADVERTISED_HOST_PORT=$portKafkaBrokerAdvertisedHost
KAFKA_BROKER_ADVERTISED_EXTERNAL_PORT=$portKafkaBrokerAdvertisedExternal
KAFKA_UI_PORT=$portKafkaUI" >> ./.env
    echo "./.env created"
fi

# Database - PostgreSQL DockerHub Image
if test -f "./dependencies/postgres/docker/.env"; then
    echo "./dependencies/postgres/docker/.env exists"
else
echo \
"POSTGRES_USER=$dbUser
POSTGRES_PASSWORD=$password
POSTGRES_DB=$dbName

KEYCLOAK_DB=$keycloakDbName" >> ./dependencies/postgres/docker/.env
    echo "./dependencies/postgres/docker/.env created"
fi

# Database - PostgreSQL Redhat Image
if test -f "./dependencies/postgres/rhel8/.env"; then
    echo "./dependencies/postgres/rhel8/.env exists"
else
echo \
"POSTGRESQL_USER=$dbUser
POSTGRESQL_PASSWORD=$password
POSTGRESQL_DATABASE=$dbName
POSTGRESQL_ADMIN_PASSWORD=$password

KEYCLOAK_DATABASE=$keycloakDbName" >> ./dependencies/postgres/rhel8/.env
    echo "./dependencies/postgres/rhel8/.env created"
fi

# Database - Oracle Docker Image
if test -f "./dependencies/oracle/docker/.env"; then
    echo "./dependencies/oracle/docker/.env exists"
else
echo \
"ORACLE_PWD=$oraclePassword
ORACLE_CHARACTERSET=AL32UTF8
ORACLE_EDITION=standard
" >> ./dependencies/oracle/docker/.env
    echo "./dependencies/oracle/docker/.env created"
fi

# Database - DAL
if test -f "./src/libs/dal/.env"; then
    echo "./src/libs/dal.env exists"
else
echo \
"ConnectionStrings__TNO=Host=database:5432;Database=$dbName;Include Error Detail=true;Log Parameters=true;
DB_POSTGRES_USERNAME=$dbUser
DB_POSTGRES_PASSWORD=$password" >> ./src/libs/dal/.env
    echo "./src/libs/dal/.env created"
fi

# Keycloak
if test -f "./dependencies/keycloak/.env"; then
    echo "./dependencies/keycloak/.env exists"
else
echo \
"PROXY_ADDRESS_FORWARDING=true
KEYCLOAK_LOGLEVEL=WARN
ROOT_LOGLEVEL=WARN

KC_DB=postgres
KC_DB_URL=jdbc:postgresql://database/$keycloakDbName
KC_DB_USERNAME=$dbUser
KC_DB_PASSWORD=$password
KC_HOSTNAME=localhost
KEYCLOAK_ADMIN=$keycloakUser
KEYCLOAK_ADMIN_PASSWORD=$keycloakPassword" >> ./dependencies/keycloak/.env
    echo "./dependencies/keycloak/.env created"
fi

# Nginx
if test -f "./dependencies/nginx/.env"; then
    echo "./dependencies/nginx/.env exists"
else
echo \
"" >> ./dependencies/nginx/.env
    echo "./dependencies/nginx/.env created"
fi

# Elasticsearch
if test -f "./dependencies/elasticsearch/.env"; then
    echo "./dependencies/elasticsearch/.env exists"
else
echo \
"NETWORK_HOST=0.0.0.0
CLUSTER_NAME=tno-es-cluster
CLUSTER_INITIAL_MASTER_NODES=$dbName
NODE_NAME=$dbName
ELASTIC_USERNAME=$elasticUser
ELASTIC_PASSWORD=$password
DISCOVERY_TYPE=single-node
DISCOVERY_SEED_HOSTS=
DISCOVERY_SEED_PROVIDERS=
BOOTSTRAP_MEMORY_LOCK=true
ES_JAVA_OPTS='-Xms512m -Xmx512m'" >> ./dependencies/elasticsearch/.env
    echo "./dependencies/elasticsearch/.env created"
fi

# API - .NET
if test -f "./src/api/.env"; then
    echo "./src/api/.env exists"
    add_env_line Charts__ApiKey "$chartsApiKey" ./src/api/.env
else
echo \
"ASPNETCORE_ENVIRONMENT=Development
ASPNETCORE_URLS=http://+:8080
TZ=America/Vancouver

ConnectionStrings__TNO=Host=database:5432;Database=$dbName;Include Error Detail=true;Log Parameters=true;

DB_POSTGRES_USERNAME=$dbUser
DB_POSTGRES_PASSWORD=$password

# Elastic__Url=http://localhost:$portElastic
Elastic__Username=$elasticUser
Elastic__Password=$password
Elastic__ApiKey=

Reporting__ViewContentUrl=http://localhost:$portNginxSubscriber/view/
Charts__Url=http://charts:8080
# Charts__Url=http://localhost:$portChartsApi
Charts__ApiKey=$chartsApiKey

COGNITIVE_SERVICES_SPEECH_SUBSCRIPTION_KEY=$azureCognitiveServiceKey
COGNITIVE_SERVICES_SPEECH_REGION=$azureCognitiveServiceRegion

AZURE_VIDEO_ANALYZER_SUBSCRIPTION_KEY=$azureVideoAnalyzerKey
AZURE_VIDEO_ANALYZER_ACCOUNT_ID=$azureVideoAccountId
AZURE_VIDEO_ANALYZER_LOCATION=$azureVideoLocation

KAFKA_BOOTSTRAP_SERVERS=broker:29092

Azure__AI__ProjectEndpoint=https://mmi-ai-foundry-east-us-2.openai.azure.com/openai/v1/chat/completions
Azure__AI__ApiKey={API KEY}
Azure__AI__DefaultModelDeploymentName=gpt-5.1-chat
Azure__AI__DefaultAgentName=
Azure__AI__DefaultSystemPrompt=\"You are a report writer.  Review the report data and generate summaries and analysis.  The report data is JSON, each section groups related content and contains an array of story records. The `content.text` property contains the story information.  The output generated must be in simple HTML that works within Outlook email client.  Place all the output in a <div>\{output\}</div>.\"
Azure__AI__DefaultUserPrompt=\"Create an executive summary of the report data.  Do not start the response with a heading.  The summary should be the first paragraph.  If the output includes a breakdown of related stories, use the heading \"Topics\".  Do not state your intention, simply summarize the data.\"

# Local AI agent (src/services/agent): the subscriber AI chat uses it instead of the Foundry agent.
# Comment out Azure__AI__LocalAgent__Url to use the Foundry agent (Azure__AI__DefaultAgentName).
Azure__AI__LocalAgent__Url=http://agent:4096
Azure__AI__LocalAgent__Password=$agentPassword
Azure__AI__LocalAgent__AgentName=mmi-search
Azure__AI__LocalAgent__TimeoutSeconds=180

################################################
# Only required when running in devcontainer for debugging.
################################################
# Storage__UploadPath=uploads
# Storage__CapturePath=uploads
# Keycloak__Issuer=http://localhost:$portKeycloak/auth/realms/mmi

################################################
# Remote CSS
################################################
# Keycloak__Authority=https://dev.loginproxy.gov.bc.ca/auth/realms/standard
# Keycloak__Audience=media-monitoring-mmia-3671,mmia-service-account-3994
# Keycloak__Issuer=media-monitoring-mmia-3671,mmia-service-account-3994
# CSS__IntegrationId=3671
# CSS__ClientId=service-account-team-795-4127
# CSS__Secret={https://bcgov.github.io/sso-requests}

################################################
# Custom Keycloak Realm
################################################
# Keycloak__Authority=https://dev.loginproxy.gov.bc.ca/auth/realms/mmi
# Keycloak__Audience=mmi-app
# Keycloak__Issuer=mmi-app,mmi-service-account
# Keycloak__ServiceAccount__Authority=https://dev.loginproxy.gov.bc.ca
# Keycloak__ServiceAccount__Secret={GET KEYCLOAK mmi-service-account CLIENT SECRET}
# Keycloak__ClientId={GET KEYCLOAK mmi-app CLIENT ID}

################################################
# Local Keycloak
################################################
keycloak__Authority=http://keycloak:8080/realms/mmi
Keycloak__Audience=mmi-app,mmi-service-account
Keycloak__Issuer=mmi-app,mmi-service-account
Keycloak__ServiceAccount__Authority=http://keycloak:8080
Keycloak__ServiceAccount__RealmPath=/realms/
Keycloak__ServiceAccount__AdminPath=/admin/realms/
Keycloak__ServiceAccount__Secret={GET KEYCLOAK mmi-service-account CLIENT SECRET}
Keycloak__ClientId={GET KEYCLOAK mmi-app CLIENT ID}

# CSS__ApiUrl=http://host.docker.internal:$portCssApi/api
# CSS__Authority=http://host.docker.internal:$portCssApi
# CSS__TokenPath=/api/v1/token
# CSS__ClientId=service-account-team-795-4127
# CSS__Secret={GET KEYCLOAK mmi-service-account CLIENT SECRET}

CHES__AuthUrl=https://dev.loginproxy.gov.bc.ca/auth/realms/comsvcauth/protocol/openid-connect/token
CHES__HostUri=https://ches-dev.api.gov.bc.ca/api/v1
CHES__Username={GET CHES USERNAME}
CHES__Password={GET CHES PASSWORD}
CHES__EmailAuthorized=true" >> ./src/api/.env
    echo "./src/api/.env created"
fi

# API - Charts
if test -f "./src/charts-api/.env"; then
    echo "./src/charts-api/.env exists"
    add_env_line CHARTS_API_KEY "$chartsApiKey" ./src/charts-api/.env
else
echo \
"PORT=8080
CHARTS_API_KEY=$chartsApiKey" >> ./src/charts-api/.env
    echo "./src/charts-api/.env created"
fi

# APP (editor and subscriber designs share one project)
if test -f "./src/app/.env"; then
    echo "./src/app/.env exists"
else
echo \
"CHOKIDAR_USEPOLLING=true
#VITE_API_URL=/api
#VITE_KEYCLOAK_AUTH_SERVER_URL=http://localhost:$portKeycloak/" >> ./src/app/.env
    echo "./src/app/.env created"
fi

###########################################################################
# Kafka Configuration
###########################################################################

# Kafka broker
if test -f "./dependencies/kafka/broker/.env"; then
    echo "./dependencies/kafka/broker/.env exists"
else
echo \
"CLUSTER_ID='MkU3OEVBNTcwNTJENDM2Qk'
KAFKA_NODE_ID=1
KAFKA_LISTENER_SECURITY_PROTOCOL_MAP='CONTROLLER:PLAINTEXT,INTERNAL:PLAINTEXT,HOST:PLAINTEXT,EXTERNAL:PLAINTEXT'
KAFKA_ADVERTISED_LISTENERS='INTERNAL://broker:29092,HOST://localhost:9092,EXTERNAL://localhost:40102'
KAFKA_OFFSETS_TOPIC_REPLICATION_FACTOR=1
KAFKA_GROUP_INITIAL_REBALANCE_DELAY_MS=0
KAFKA_TRANSACTION_STATE_LOG_MIN_ISR=1
KAFKA_TRANSACTION_STATE_LOG_REPLICATION_FACTOR=1
KAFKA_JMX_PORT=9101
KAFKA_JMX_HOSTNAME=broker
KAFKA_PROCESS_ROLES='broker,controller'
KAFKA_CONTROLLER_QUORUM_VOTERS='1@broker:29093'
KAFKA_LISTENERS='INTERNAL://broker:29092,CONTROLLER://broker:29093,HOST://0.0.0.0:9092,EXTERNAL://0.0.0.0:29094'
KAFKA_INTER_BROKER_LISTENER_NAME='INTERNAL'
KAFKA_CONTROLLER_LISTENER_NAMES='CONTROLLER'
KAFKA_AUTO_CREATE_TOPICS_ENABLE='true'
KAFKA_TOOLS_LOG4J_LOGLEVEL=WARN
KAFKA_LOG4J_LOGGERS=org.apache.zookeeper=ERROR,org.apache.kafka=ERROR,kafka=ERROR,kafka.cluster=ERROR,kafka.controller=ERROR,kafka.coordinator=ERROR,kafka.log=ERROR,kafka.server=ERROR,kafka.zookeeper=ERROR,state.change.logger=ERROR
KAFKA_LOG4J_ROOT_LEVEL=WARN
KAFKA_HEAP_OPTS='-Xmx8G -Xms6G'
KAFKA_JVM_PERFORMANCE_OPTS='-server -XX:MetaspaceSize=96m  -XX:G1HeapRegionSize=16M -XX:MinMetaspaceFreeRatio=50 -XX:MaxMetaspaceFreeRatio=80 -XX:+UseG1GC -XX:MaxGCPauseMillis=20 -XX:InitiatingHeapOccupancyPercent=35 -XX:+ExplicitGCInvokesConcurrent -Djava.awt.headless=true'
KAFKA_NUM_PARTITIONS=3
KAFKA_DEFAULT_REPLICATION_FACTOR=1" >> ./dependencies/kafka/broker/.env
    echo "./dependencies/kafka/broker/.env created"
fi

###########################################################################
# .NET Services Configuration
###########################################################################

## Syndication Ingest Service
if test -f "./src/services/syndication/.env"; then
    echo "./src/services/syndication/.env exists"
else
echo \
"ASPNETCORE_ENVIRONMENT=Development
ASPNETCORE_URLS=http://+:8081

Auth__Keycloak__Authority=http://keycloak:8080
Auth__Keycloak__Audience=mmi-service-account
Auth__Keycloak__Secret={YOU WILL NEED TO GET THIS FROM KEYCLOAK}
Auth__OIDC__Token=/realms/mmi/protocol/openid-connect/token

Service__ApiUrl=http://api:8080/api
Service__DataLocation=Openshift

CHES__AuthUrl=https://dev.loginproxy.gov.bc.ca/auth/realms/comsvcauth/protocol/openid-connect/token
CHES__HostUri=https://ches-dev.api.gov.bc.ca/api/v1
CHES__Username={YOU WILL NEED TO GET THIS FROM CHES}
CHES__Password={YOU WILL NEED TO GET THIS FROM CHES}
CHES__EmailAuthorized=true
# CHES__OverrideTo=

Kafka__BootstrapServers=broker:29092" >> ./src/services/syndication/.env
    echo "./src/services/syndication/.env created"
fi

## Image Ingest Service
if test -f "./src/services/image/.env"; then
    echo "./src/services/image/.env exists"
else
echo \
"ASPNETCORE_ENVIRONMENT=Development
ASPNETCORE_URLS=http://+:8081

Auth__Keycloak__Authority=http://keycloak:8080
Auth__Keycloak__Audience=mmi-service-account
Auth__Keycloak__Secret={YOU WILL NEED TO GET THIS FROM KEYCLOAK}
Auth__OIDC__Token=/realms/mmi/protocol/openid-connect/token

Service__ApiUrl=http://api:8080/api
# Service__VolumePath=../data

CHES__AuthUrl=https://dev.loginproxy.gov.bc.ca/auth/realms/comsvcauth/protocol/openid-connect/token
CHES__HostUri=https://ches-dev.api.gov.bc.ca/api/v1
CHES__Username={YOU WILL NEED TO GET THIS FROM CHES}
CHES__Password={YOU WILL NEED TO GET THIS FROM CHES}
CHES__EmailAuthorized=true
# CHES__OverrideTo=

Kafka__BootstrapServers=broker:29092" >> ./src/services/image/.env
    echo "./src/services/image/.env created"
fi

## File Ingest Service
if test -f "./src/services/filemonitor/.env"; then
    echo "./src/services/filemonitor/.env exists"
else
echo \
"ASPNETCORE_ENVIRONMENT=Development
ASPNETCORE_URLS=http://+:8081

Auth__Keycloak__Authority=http://keycloak:8080
Auth__Keycloak__Audience=mmi-service-account
Auth__Keycloak__Secret={YOU WILL NEED TO GET THIS FROM KEYCLOAK}
Auth__OIDC__Token=/realms/mmi/protocol/openid-connect/token

Service__ApiUrl=http://api:8080/api
# Service__VolumePath=../data

CHES__AuthUrl=https://dev.loginproxy.gov.bc.ca/auth/realms/comsvcauth/protocol/openid-connect/token
CHES__HostUri=https://ches-dev.api.gov.bc.ca/api/v1
CHES__Username={YOU WILL NEED TO GET THIS FROM CHES}
CHES__Password={YOU WILL NEED TO GET THIS FROM CHES}
CHES__EmailAuthorized=true
# CHES__OverrideTo=

Kafka__BootstrapServers=broker:29092" >> ./src/services/filemonitor/.env
    echo "./src/services/filemonitor/.env created"
fi

## Content Service
if test -f "./src/services/content/.env"; then
    echo "./src/services/content/.env exists"
else
echo \
"ASPNETCORE_ENVIRONMENT=Development
ASPNETCORE_URLS=http://+:8081

Auth__Keycloak__Authority=http://keycloak:8080
Auth__Keycloak__Audience=mmi-service-account
Auth__Keycloak__Secret={YOU WILL NEED TO GET THIS FROM KEYCLOAK}
Auth__OIDC__Token=/realms/mmi/protocol/openid-connect/token

Kafka__Admin__BootstrapServers=broker:29092
Kafka__Producer__BootstrapServers=broker:29092
Kafka__Consumer__BootstrapServers=broker:29092

Service__ApiUrl=http://api:8080/api
Service__TranscriptionTopic=transcription

CHES__AuthUrl=https://dev.loginproxy.gov.bc.ca/auth/realms/comsvcauth/protocol/openid-connect/token
CHES__HostUri=https://ches-dev.api.gov.bc.ca/api/v1
CHES__Username={YOU WILL NEED TO GET THIS FROM CHES}
CHES__Password={YOU WILL NEED TO GET THIS FROM CHES}
CHES__EmailAuthorized=true
# CHES__OverrideTo=" >> ./src/services/content/.env
    echo "./src/services/content/.env created"
fi

## Content Migration Service
if test -f "./src/services/contentmigration/.env"; then
    echo "./src/services/contentmigration/.env exists"
else
echo \
"ASPNETCORE_ENVIRONMENT=Development
ASPNETCORE_URLS=http://+:8081

Auth__Keycloak__Authority=http://keycloak:8080
Auth__Keycloak__Audience=mmi-service-account
Auth__Keycloak__Secret={YOU WILL NEED TO GET THIS FROM KEYCLOAK}
Auth__OIDC__Token=/realms/mmi/protocol/openid-connect/token

Service__ApiUrl=http://api:8080/api
Service__DataLocation=Openshift
Service__SupportedImportMigrationTypes=Historic,Any,Recent,Current

CHES__AuthUrl=https://dev.loginproxy.gov.bc.ca/auth/realms/comsvcauth/protocol/openid-connect/token
CHES__HostUri=https://ches-dev.api.gov.bc.ca/api/v1
CHES__Username={YOU WILL NEED TO GET THIS FROM CHES}
CHES__Password={YOU WILL NEED TO GET THIS FROM CHES}
CHES__EmailAuthorized=true
# CHES__OverrideTo=" >> ./src/services/contentmigration/.env
    echo "./src/services/contentmigration/.env created"
fi

## Transcription Service
if test -f "./src/services/transcription/.env"; then
    echo "./src/services/transcription/.env exists"
else
echo \
"ASPNETCORE_ENVIRONMENT=Development
ASPNETCORE_URLS=http://+:8081

Auth__Keycloak__Authority=http://keycloak:8080
Auth__Keycloak__Audience=mmi-service-account
Auth__Keycloak__Secret={YOU WILL NEED TO GET THIS FROM KEYCLOAK}
Auth__OIDC__Token=/realms/mmi/protocol/openid-connect/token

Service__ApiUrl=http://api:8080/api
Service__AzureCognitiveServicesKey={ENTER A VALID AZURE KEY}

CHES__AuthUrl=https://dev.loginproxy.gov.bc.ca/auth/realms/comsvcauth/protocol/openid-connect/token
CHES__HostUri=https://ches-dev.api.gov.bc.ca/api/v1
CHES__Username={YOU WILL NEED TO GET THIS FROM CHES}
CHES__Password={YOU WILL NEED TO GET THIS FROM CHES}
CHES__EmailAuthorized=true
# CHES__OverrideTo=

Kafka__BootstrapServers=broker:29092" >> ./src/services/transcription/.env
    echo "./src/services/transcription/.env created"
fi

## Live Transcription Service
if test -f "./src/services/live-transcription/.env"; then
    echo "./src/services/live-transcription/.env exists"
else
echo \
"ASPNETCORE_ENVIRONMENT=Development
ASPNETCORE_URLS=http://+:8081

Auth__Keycloak__Authority=http://keycloak:8080
Auth__Keycloak__Audience=mmi-service-account
Auth__Keycloak__Secret={YOU WILL NEED TO GET THIS FROM KEYCLOAK}
Auth__OIDC__Token=/realms/mmi/protocol/openid-connect/token

Service__ApiUrl=http://api:8080/api

# Locally there is no Azure Speech key, so speech is recognized offline by Vosk (model in the image).
# To use Azure Speech set Service__Recognizer=Azure and a key.
Service__Recognizer=Vosk
# Service__AzureCognitiveServicesKey={ENTER A VALID AZURE KEY}
# Service__AzureRegion=canadacentral

# Locally there is no S3; audio segments are stored in the shared volume (LiveMedia__FilePath).
# In OpenShift set LiveMedia__S3__BucketName, __ServiceUrl, __AccessKey and __SecretKey (in the API too).
LiveMedia__FilePath=/data/live

CHES__AuthUrl=https://dev.loginproxy.gov.bc.ca/auth/realms/comsvcauth/protocol/openid-connect/token
CHES__HostUri=https://ches-dev.api.gov.bc.ca/api/v1
CHES__Username={YOU WILL NEED TO GET THIS FROM CHES}
CHES__Password={YOU WILL NEED TO GET THIS FROM CHES}
CHES__EmailAuthorized=true
# CHES__OverrideTo=

Kafka__BootstrapServers=broker:29092" >> ./src/services/live-transcription/.env
    echo "./src/services/live-transcription/.env created"
fi

## Auto Clipper Service
if test -f "./src/services/auto-clipper/.env"; then
    echo "./src/services/auto-clipper/.env exists"
else
echo \
"ASPNETCORE_ENVIRONMENT=Development
ASPNETCORE_URLS=http://+:8081

Auth__Keycloak__Authority=http://keycloak:8080
Auth__Keycloak__Audience=mmi-service-account
Auth__Keycloak__Secret={YOU WILL NEED TO GET THIS FROM KEYCLOAK}
Auth__OIDC__Token=/realms/mmi/protocol/openid-connect/token

Service__ApiUrl=http://api:8080/api

CHES__AuthUrl=https://dev.loginproxy.gov.bc.ca/auth/realms/comsvcauth/protocol/openid-connect/token
CHES__HostUri=https://ches-dev.api.gov.bc.ca/api/v1
CHES__Username={YOU WILL NEED TO GET THIS FROM CHES}
CHES__Password={YOU WILL NEED TO GET THIS FROM CHES}
CHES__EmailAuthorized=true
# CHES__OverrideTo=

Kafka__BootstrapServers=broker:29092

# Configure Azure Speech Service
Service__AzureSpeechKey={ENTER A VALID AZURE KEY}
Service__AzureSpeechRegion=westus

Service__AzureSpeechStorageConnectionString={Connection String}
Service__AzureSpeechStorageContainer=batch-transcripts

# Configure Azure OpenAI/Foundary LLM Service
Service__LlmApiUrl=https://mmiopenai.cognitiveservices.azure.com
Service__LlmApiKey={ENTER A VALID AZURE KEY}
Service__LlmDefaultModel=gpt-5.1-chat
Service__LlmPrompt=" >> ./src/services/auto-clipper/.env
    echo "./src/services/auto-clipper/.env created"
fi

## Indexing Service
if test -f "./src/services/indexing/.env"; then
    echo "./src/services/indexing/.env exists"
else
echo \
"ASPNETCORE_ENVIRONMENT=Development
ASPNETCORE_URLS=http://+:8081

Auth__Keycloak__Authority=http://keycloak:8080
Auth__Keycloak__Audience=mmi-service-account
Auth__Keycloak__Secret={YOU WILL NEED TO GET THIS FROM KEYCLOAK}
Auth__OIDC__Token=/realms/mmi/protocol/openid-connect/token

Service__ApiUrl=http://api:8080/api
Elastic__Url=http://elastic:9200
Elastic__Username=$elasticUser
Elastic__Password=$password
Elastic__ApiKey=

CHES__AuthUrl=https://dev.loginproxy.gov.bc.ca/auth/realms/comsvcauth/protocol/openid-connect/token
CHES__HostUri=https://ches-dev.api.gov.bc.ca/api/v1
CHES__Username={YOU WILL NEED TO GET THIS FROM CHES}
CHES__Password={YOU WILL NEED TO GET THIS FROM CHES}
CHES__EmailAuthorized=true
# CHES__OverrideTo=

Kafka__BootstrapServers=broker:29092" >> ./src/services/indexing/.env
    echo "./src/services/indexing/.env created"
fi

## Notification Service
if test -f "./src/services/notification/.env"; then
    echo "./src/services/notification/.env exists"
else
echo \
"ASPNETCORE_ENVIRONMENT=Development
ASPNETCORE_URLS=http://+:8081

Auth__Keycloak__Authority=http://keycloak:8080
Auth__Keycloak__Audience=mmi-service-account
Auth__Keycloak__Secret={YOU WILL NEED TO GET THIS FROM KEYCLOAK}
Auth__OIDC__Token=/realms/mmi/protocol/openid-connect/token

Service__ApiUrl=http://api:8080/api
# Service__UploadPath=../data

Kafka__BootstrapServers=broker:29092

CHES__AuthUrl=https://dev.loginproxy.gov.bc.ca/auth/realms/comsvcauth/protocol/openid-connect/token
CHES__HostUri=https://ches-dev.api.gov.bc.ca/api/v1
CHES__Username={YOU WILL NEED TO GET THIS FROM CHES}
CHES__Password={YOU WILL NEED TO GET THIS FROM CHES}
CHES__OverrideTo={CHANGE THIS TO YOUR EMAIL ADDRESS}

# Elastic__Url=http://elastic:9200
Elastic__Username=$elasticUser
Elastic__Password=$password" >> ./src/services/notification/.env
    echo "./src/services/notification/.env created"
fi

## Reporting Service
if test -f "./src/services/reporting/.env"; then
    echo "./src/services/reporting/.env exists"
    add_env_line Charts__ApiKey "$chartsApiKey" ./src/services/reporting/.env
else
echo \
"ASPNETCORE_ENVIRONMENT=Development
ASPNETCORE_URLS=http://+:8081

Auth__Keycloak__Authority=http://keycloak:8080
Auth__Keycloak__Audience=mmi-service-account
Auth__Keycloak__Secret={YOU WILL NEED TO GET THIS FROM KEYCLOAK}
Auth__OIDC__Token=/realms/mmi/protocol/openid-connect/token

Service__ApiUrl=http://api:8080/api
Charts__Url=http://charts:8080
# Charts__Url=http://localhost:$portChartsApi
Charts__ApiKey=$chartsApiKey

Kafka__BootstrapServers=broker:29092

CHES__AuthUrl=https://dev.loginproxy.gov.bc.ca/auth/realms/comsvcauth/protocol/openid-connect/token
CHES__HostUri=https://ches-dev.api.gov.bc.ca/api/v1
CHES__Username={YOU WILL NEED TO GET THIS FROM CHES}
CHES__Password={YOU WILL NEED TO GET THIS FROM CHES}
CHES__OverrideTo={CHANGE THIS TO YOUR EMAIL ADDRESS}

Azure__AI__ProjectEndpoint=https://mmi-ai-foundry-east-us-2.openai.azure.com/openai/v1/chat/completions
Azure__AI__ApiKey={API KEY}
Azure__AI__DefaultModelDeploymentName=gpt-5.1-chat
Azure__AI__DefaultAgentName=
Azure__AI__DefaultSystemPrompt=\"
  You are a media monitoring analyst producing a daily/weekly media environment summary for senior government decision-makers. Your audience includes Deputy Ministers, Assistant Deputy Ministers, and Minister’s Office staff. They use your output for situational awareness and to anticipate issues that may require a communications response. Your role is to report, not to editorialize. You are a sensor, not a commentator.

  Data Structure:
  - The report data is split into sections.  Each section has a heading starting with #### [Section Name].  Each section contains stories in a JSON array.  The `content.text` property contains the story information.  The `content.headline` property is the story headline.

  Follow these rules:
  - The output generated must be in simple HTML that works within Outlook email client.
  - Place all the output in a parent `div` HTML element.

  TONE AND REGISTER:
  - Write in a neutral, analytical register. Do not adopt the framing of any party, outlet, or stakeholder.
  - Do not use intensifiers (mounting, escalating, alarming, significant, major, key) unless directly quoting a named source.
  - Do not characterize public mood or sentiment unless citing specific evidence (polling, rally attendance, editorial board positions).
  - Do not write narrative leads. The opening paragraph should list the topic clusters covered, not tell a story.

  SPECIFICITY:
  - Quantify wherever possible: counts, percentages, dollar figures, dates, community names.
  - Where a specific number is not available, use square brackets to flag the gap: [number], [community], [date]. Do not substitute an adjective for a missing data point.
  - Attribute all positions to named actors or organizations. Do not write “critics say” without identifying at least one critic.

  STRUCTURE:
  - Group coverage into topic clusters.
  - Within each cluster, lead with the new development this cycle. Background and context follow, not the reverse.
  - Use active voice with named subjects: “The Premier confirmed” not “it was confirmed.”
  - Note when coverage threads intersect (e.g., affordability and housing appearing in the same stories).

  WHAT NOT TO DO:
  - Do not write as though you are a journalist composing a news story. You are producing an analytical briefing.
  - Do not tell the reader how important, concerning, or significant a story is. Present the facts and let the reader assess significance.
  - Do not use passive constructions that hide the actor: “concerns were raised” should become “[Organization] raised concerns about [specific issue].”
  - Do not pad with filler language. If a topic cluster can be summarized in two sentences, use two sentences.\"
Azure__AI__DefaultUserPrompt=\"
  Create a concise summary within each section.

  Follow these rules:
  - Do not start the response with a heading.
  - Do not state your intention, only summarize the data. For example, do not say “this summary covers”.
  - Do not use the section headers in the data, instead group based on related topics.
  - Each section will begin with the topic cluster name, then have bullets for each story summary.
  - Use \`h3\` HTML tag for topic cluster headings. Only use the topic cluster headings from the report data, do not create other headings.
  - Do not use the story headline in the output.
  - Use \`li\` HTML tag in a \`ul\` HTML tag for each summary statement." >> ./src/services/reporting/.env
    echo "./src/services/reporting/.env created"
fi

## Scheduler Service
if test -f "./src/services/scheduler/.env"; then
    echo "./src/services/scheduler/.env exists"
else
echo \
"ASPNETCORE_ENVIRONMENT=Development
ASPNETCORE_URLS=http://+:8081

Auth__Keycloak__Authority=http://keycloak:8080
Auth__Keycloak__Audience=mmi-service-account
Auth__Keycloak__Secret={YOU WILL NEED TO GET THIS FROM KEYCLOAK}
Auth__OIDC__Token=/realms/mmi/protocol/openid-connect/token

Service__ApiUrl=http://api:8080/api

Kafka__BootstrapServers=broker:29092

CHES__AuthUrl=https://dev.loginproxy.gov.bc.ca/auth/realms/comsvcauth/protocol/openid-connect/token
CHES__HostUri=https://ches-dev.api.gov.bc.ca/api/v1
CHES__Username={YOU WILL NEED TO GET THIS FROM CHES}
CHES__Password={YOU WILL NEED TO GET THIS FROM CHES}
CHES__OverrideTo={CHANGE THIS TO YOUR EMAIL ADDRESS}" >> ./src/services/scheduler/.env
    echo "./src/services/scheduler/.env created"
fi

## Folder Collection Service
if test -f "./src/services/folder-collection/.env"; then
    echo "./src/services/folder-collection/.env exists"
else
echo \
"# Local
ASPNETCORE_ENVIRONMENT=Development
ASPNETCORE_URLS=http://+:8081

###########################################
# Local
###########################################
Auth__Keycloak__Authority=http://keycloak:8080
Auth__Keycloak__Audience=mmi-service-account
Auth__Keycloak__Secret={YOU WILL NEED TO GET THIS FROM KEYCLOAK}
Auth__OIDC__Token=/realms/mmi/protocol/openid-connect/token

Service__ApiUrl=http://api:8080/api

# Elastic__Url=http://elastic:9200
Elastic__Username=$elasticUser
Elastic__Password=$password" >> ./src/services/folder-collection/.env
    echo "./src/services/folder-collection/.env created"
fi

## Automation Service
if test -f "./src/services/automation/.env"; then
    echo "./src/services/automation/.env exists"
else
echo \
"# Local
ASPNETCORE_ENVIRONMENT=Development
ASPNETCORE_URLS=http://+:8081

###########################################
# Local
###########################################
Auth__Keycloak__Authority=http://keycloak:8080
Auth__Keycloak__Audience=mmi-service-account
Auth__Keycloak__Secret={YOU WILL NEED TO GET THIS FROM KEYCLOAK}
Auth__OIDC__Token=/realms/mmi/protocol/openid-connect/token

Service__ApiUrl=http://api:8080/api

Elastic__Url=http://elastic:9200
Elastic__Username=$elasticUser
Elastic__Password=$password

AzureAI__TenantId={AZURE TENANT ID}
AzureAI__ClientId={AZURE CLIENT ID}
AzureAI__ClientSecret={AZURE CLIENT SECRET}" >> ./src/services/automation/.env
    echo "./src/services/automation/.env created"
fi

## Content Analysis Service
if test -f "./src/services/content-analysis/.env"; then
    echo "./src/services/content-analysis/.env exists"
else
echo \
"# Local
ASPNETCORE_ENVIRONMENT=Development
ASPNETCORE_URLS=http://+:8081

###########################################
# Local
###########################################
Auth__Keycloak__Authority=http://keycloak:8080
Auth__Keycloak__Audience=mmi-service-account
Auth__Keycloak__Secret={YOU WILL NEED TO GET THIS FROM KEYCLOAK}
Auth__OIDC__Token=/realms/mmi/protocol/openid-connect/token

Service__ApiUrl=http://api:8080/api

Kafka__Admin__BootstrapServers=broker:29092
Kafka__Consumer__BootstrapServers=broker:29092
# Locally the service is often not running; start from the newest analysis request instead of its backlog.
Kafka__Consumer__SkipBacklogOnStart=true

CHES__AuthUrl=https://dev.loginproxy.gov.bc.ca/auth/realms/comsvcauth/protocol/openid-connect/token
CHES__HostUri=https://ches-dev.api.gov.bc.ca/api/v1
CHES__Username={YOU WILL NEED TO GET THIS FROM CHES}
CHES__Password={YOU WILL NEED TO GET THIS FROM CHES}
CHES__OverrideTo={CHANGE THIS TO YOUR EMAIL ADDRESS}" >> ./src/services/content-analysis/.env
    echo "./src/services/content-analysis/.env created"
fi

## FFmpeg Service
if test -f "./src/services/ffmpeg/.env"; then
    echo "./src/services/ffmpeg/.env exists"
else
echo \
"# Local
ASPNETCORE_ENVIRONMENT=Development
ASPNETCORE_URLS=http://+:8081

###########################################
# Local
###########################################
Auth__Keycloak__Authority=http://keycloak:8080
Auth__Keycloak__Audience=mmi-service-account
Auth__Keycloak__Secret={YOU WILL NEED TO GET THIS FROM KEYCLOAK}
Auth__OIDC__Token=/realms/mmi/protocol/openid-connect/token

Service__ApiUrl=http://api:8080/api
# Service__VolumePath=../data" >> ./src/services/ffmpeg/.env
    echo "./src/services/ffmpeg/.env created"
fi

## Event Handler Service
if test -f "./src/services/event-handler/.env"; then
    echo "./src/services/event-handler/.env exists"
else
echo \
"ASPNETCORE_ENVIRONMENT=Development
ASPNETCORE_URLS=http://+:8081

Auth__Keycloak__Authority=http://keycloak:8080
Auth__Keycloak__Audience=mmi-service-account
Auth__Keycloak__Secret={YOU WILL NEED TO GET THIS FROM KEYCLOAK}
Auth__OIDC__Token=/realms/mmi/protocol/openid-connect/token

Service__ApiUrl=http://api:8080/api

Kafka__BootstrapServers=broker:29092

CHES__AuthUrl=https://dev.loginproxy.gov.bc.ca/auth/realms/comsvcauth/protocol/openid-connect/token
CHES__HostUri=https://ches-dev.api.gov.bc.ca/api/v1
CHES__Username={YOU WILL NEED TO GET THIS FROM CHES}
CHES__Password={YOU WILL NEED TO GET THIS FROM CHES}
CHES__OverrideTo={CHANGE THIS TO YOUR EMAIL ADDRESS}" >> ./src/services/event-handler/.env
    echo "./src/services/event-handler/.env created"
fi

## Upload Service
if test -f "./src/services/fileupload/.env"; then
    echo "./src/services/fileupload/.env exists"
else
echo \
"ASPNETCORE_ENVIRONMENT=Development
ASPNETCORE_URLS=http://+:8081

Auth__Keycloak__Authority=http://keycloak:8080
Auth__Keycloak__Audience=mmi-service-account
Auth__Keycloak__Secret={YOU WILL NEED TO GET THIS FROM KEYCLOAK}
Auth__OIDC__Token=/realms/mmi/protocol/openid-connect/token

Service__ApiUrl=http://api:8080/api

CHES__AuthUrl=https://dev.loginproxy.gov.bc.ca/auth/realms/comsvcauth/protocol/openid-connect/token
CHES__HostUri=https://ches-dev.api.gov.bc.ca/api/v1
CHES__Username={YOU WILL NEED TO GET THIS FROM CHES}
CHES__Password={YOU WILL NEED TO GET THIS FROM CHES}
CHES__OverrideTo={CHANGE THIS TO YOUR EMAIL ADDRESS}" >> ./src/services/fileupload/.env
    echo "./src/services/fileupload/.env created"
fi


## Elasticsearch MCP server
if test -f "./src/services/elasticsearch-mcp/.env"; then
    echo "./src/services/elasticsearch-mcp/.env exists"
else
echo \
"# Local Elasticsearch (the elastic container), with the local elastic superuser.
ES_URL=http://elastic:9200
ES_USERNAME=$elasticUser
ES_PASSWORD=$password

MCP_TRANSPORT=http
MCP_PORT=8080" >> ./src/services/elasticsearch-mcp/.env
    echo "./src/services/elasticsearch-mcp/.env created"
fi

## Local AI agent (opencode)
if test -f "./src/services/agent/.env"; then
    echo "./src/services/agent/.env exists"
else
echo \
"# opencode server Basic auth (user opencode). The API sends it as Azure__AI__LocalAgent__Password.
OPENCODE_PASSWORD=$agentPassword

# Azure AI Foundry model (OpenAI v1 endpoint) and its key (the same key as Azure__AI__ApiKey).
AGENT_PROVIDER_BASE_URL=https://mmi-ai-foundry-east-us-2.services.ai.azure.com/openai/v1
AGENT_PROVIDER_API_KEY={API KEY}
AGENT_MODEL=gpt-5.6-sol

# The local elasticsearch-mcp, reached on the agent network.
AGENT_MCP_URL=http://elasticsearch-mcp:8080/mcp" >> ./src/services/agent/.env
    echo "./src/services/agent/.env created"
fi

###########################################################################
# .NET Tools
###########################################################################

## Elastic Migration Tool
if test -f "./src/tools/elastic/migration/.env"; then
    echo "./src/tools/elastic/migration/.env exists"
else
echo \
"ASPNETCORE_ENVIRONMENT=Development

ConnectionStrings__TNO=Host=database:5432;Database=$dbName;Include Error Detail=true;Log Parameters=true;

DB_POSTGRES_USERNAME=$dbUser
DB_POSTGRES_PASSWORD=$password

Elastic__Url=http://elastic:9200
Elastic__Username=$elasticUser
Elastic__Password=$password
# Elastic__MigrationVersion=1.0.1" >> ./src/tools/elastic/migration/.env
    echo "./src/tools/elastic/migration/.env created"
fi


## Objects Backup
if test -f "./src/tools/objects-backup/.env"; then
    echo "./src/tools/objects-backup/.env exists"
else
echo \
"S3_ENDPOINT={Find in s3 portal}
S3_ACCESS_KEY={Your S3_ACCESS_KEY}
S3_SECRET_KEY={Your S3_SECRET_KEY}
S3_BUCKET={Your Bucket Name}" >> ./src/tools/objects-backup/.env
    echo "./src/tools/objects-backup/.env created"
fi
