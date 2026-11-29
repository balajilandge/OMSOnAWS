# AWS tear-down report

- Account: 796494496353, region us-east-1
- Started: 2026-11-28T17:24:52Z (UTC)   Finished: 2026-11-28T17:33:12Z (UTC)
- Result: everything was taken down, nothing from the OMS environment is left

> Note: the first run of the script lost its AWS sign-in half-way through the stack delete, and CloudFormation finished deleting the stack (and most secrets, log groups and bucket contents) on its own. This report comes from the second run, so the "before" counts for secrets and log groups only cover what was still left; the stack resource list below is complete.

## Stacks deleted
| Stack | State before | State now |
|---|---|---|
| omsonaws | DELETE_IN_PROGRESS | NONE |
| omsonaws-bootstrap | UPDATE_COMPLETE | NONE |

## Resources that were in the stacks
### omsonaws (145 resources)
| Type | Count |
|---|---|
| AWS::CloudWatch::Alarm | 20 |
| AWS::Logs::LogGroup | 12 |
| AWS::Lambda::Function | 11 |
| AWS::SQS::Queue | 10 |
| AWS::SecretsManager::Secret | 9 |
| AWS::Scheduler::Schedule | 7 |
| AWS::IAM::Role | 7 |
| AWS::Lambda::Permission | 6 |
| AWS::CloudFront::Distribution | 6 |
| AWS::ApiGatewayV2::Route | 6 |
| AWS::ApiGatewayV2::Integration | 6 |
| AWS::Lambda::EventSourceMapping | 5 |
| AWS::EC2::SecurityGroup | 5 |
| AWS::ECS::TaskDefinition | 4 |
| AWS::S3::BucketPolicy | 3 |
| AWS::S3::Bucket | 3 |
| AWS::EC2::VPCEndpoint | 3 |
| AWS::DynamoDB::Table | 3 |
| AWS::XRay::Group | 2 |
| AWS::CloudFront::Function | 2 |
| AWS::XRay::SamplingRule | 1 |
| AWS::WAFv2::WebACL | 1 |
| AWS::SNS::Topic | 1 |
| AWS::RDS::DBSubnetGroup | 1 |
| AWS::RDS::DBInstance | 1 |
| AWS::IAM::ManagedPolicy | 1 |
| AWS::IAM::InstanceProfile | 1 |
| AWS::ECS::Cluster | 1 |
| AWS::EC2::SecurityGroupIngress | 1 |
| AWS::EC2::Instance | 1 |
| AWS::CloudFront::OriginAccessControl | 1 |
| AWS::Bedrock::GuardrailVersion | 1 |
| AWS::Bedrock::Guardrail | 1 |
| AWS::ApiGatewayV2::Stage | 1 |
| AWS::ApiGatewayV2::Api | 1 |

### omsonaws-bootstrap (5 resources)
| Type | Count |
|---|---|
| AWS::ECR::Repository | 2 |
| AWS::S3::Bucket | 1 |
| AWS::IAM::Role | 1 |
| AWS::IAM::Policy | 1 |

## Data and extras removed outside the stacks
- Database: omsonaws-database-ylmwciz5nryj (db.t3.micro, sqlserver-ex, 20 GB, Multi-AZ False, 7 days of backups)
- Snapshots and backups deleted: 7
  - omsonaws-cleanup-202611281303 (manual, 20 GB)
  - omsonaws-predeploy-202611281145-3a8be70 (manual, 20 GB)
  - omsonaws-predeploy-202611281311-937b58a (manual, 20 GB)
  - omsonaws-predeploy-202611281516-e1750fb (manual, 20 GB)
  - omsonaws-snapshot-database-aac6w7ucb701 (manual, 20 GB)
  - rds:omsonaws-database-ylmwciz5nryj-2026-11-27-03-46 (automated, 20 GB)
  - rds:omsonaws-database-ylmwciz5nryj-2026-11-28-03-46 (automated, 20 GB)
- Secrets deleted without recovery window: 1
  - omsonaws/db-master
- Log groups deleted: 0
- Buckets emptied and deleted:
  - omsonaws-artifacts-796494496353
- Container repositories deleted (images in each):
  - omsonaws/jobs (35 images)
  - omsonaws/db-deploy (36 images)

## Check after the tear-down
| Resource type | Result |
|---|---|
| stacks | none left |
| buckets | none left |
| ECR repositories | none left |
| RDS instances | none left |
| RDS snapshots | none left |
| secrets | none left |
| Lambda functions | none left |
| DynamoDB tables | none left |
| SQS queues | none left |
| CloudFront | none left |
| WAF web ACLs | none left |
| ECS clusters | none left |
| EC2 instances | none left |
| VPC endpoints | none left |
| SNS topics | none left |
| CloudWatch alarms | none left |
| IAM roles | none left |
| log groups | none left |

## Kept on purpose
- IAM OIDC provider token.actions.githubusercontent.com and IAM role GitHubActions-OMSOnAWS (free; the GitHub pipeline signs in through them)
- The account's default VPC and its subnets
- GitHub repository variables and the repository itself

## Full resource list that existed
### omsonaws
```
AWS::SecretsManager::Secret        AdminAlcSecret                     arn:aws:secretsmanager:us-east-1:796494496353:secret:omsonaws/backoffice-admin-alc-TjBdrO
AWS::SecretsManager::Secret        AdminArcSecret                     arn:aws:secretsmanager:us-east-1:796494496353:secret:omsonaws/backoffice-admin-arc-OTKUd6
AWS::SNS::Topic                    AlertsTopic                        arn:aws:sns:us-east-1:796494496353:omsonaws-alerts
AWS::Scheduler::Schedule           AnbCashDepositSchedule             omsonaws-anb-cash-deposit
AWS::ECS::TaskDefinition           AnbCashDepositTask                 arn:aws:ecs:us-east-1:796494496353:task-definition/omsonaws-anb-cash-deposit:28
AWS::Scheduler::Schedule           AnbWithdrawalsSchedule             omsonaws-anb-withdrawals
AWS::ECS::TaskDefinition           AnbWithdrawalsTask                 arn:aws:ecs:us-east-1:796494496353:task-definition/omsonaws-anb-withdrawals:28
AWS::EC2::SecurityGroup            ApiSecurityGroup                   sg-0fc72efeb19a67954
AWS::CloudWatch::Alarm             ApiServerErrorsAlarm               omsonaws-api-5xx
AWS::Scheduler::Schedule           ApxSyncSchedule                    omsonaws-apx-sync
AWS::ECS::TaskDefinition           ApxSyncTask                        arn:aws:ecs:us-east-1:796494496353:task-definition/omsonaws-apx-sync:31
AWS::CloudFront::Distribution      ArcBackofficeDistribution          ETTLV8HXISEFF
AWS::CloudFront::Distribution      ArcCustomerDistribution            EHH09CK22LC9U
AWS::CloudFront::Distribution      ArcOnboardingDistribution          ENCTHKRP8NP0V
AWS::CloudWatch::Alarm             AuthDlqAlarm                       omsonaws-auth-dead-letters
AWS::SQS::Queue                    AuthEventsDlq                      https://sqs.us-east-1.amazonaws.com/796494496353/omsonaws-auth-events-dlq
AWS::Lambda::Function              AuthEventsFunction                 omsonaws-auth-events
AWS::CloudWatch::Alarm             AuthEventsFunctionErrorsAlarm      omsonaws-auth-events-errors
AWS::Logs::LogGroup                AuthEventsLogGroup                 /aws/lambda/omsonaws-auth-events
AWS::Lambda::EventSourceMapping    AuthEventsMapping                  1a0ca3c0-a7f5-4362-96ab-03270fe981bf
AWS::SQS::Queue                    AuthEventsQueue                    https://sqs.us-east-1.amazonaws.com/796494496353/omsonaws-auth-events
AWS::Lambda::Function              AuthFunction                       omsonaws-auth
AWS::CloudWatch::Alarm             AuthFunctionErrorsAlarm            omsonaws-auth-errors
AWS::ApiGatewayV2::Integration     AuthIntegration                    j87xjon
AWS::Logs::LogGroup                AuthLogGroup                       /aws/lambda/omsonaws-auth
AWS::Scheduler::Schedule           AuthOutboxSweepSchedule            omsonaws-auth-outbox-sweep
AWS::Lambda::Permission            AuthPermission                     omsonaws-AuthPermission-kPB8fM40MgWs
AWS::ApiGatewayV2::Route           AuthRoute                          dn468pq
AWS::S3::Bucket                    BackofficeBucket                   omsonaws-backoffice-796494496353
AWS::S3::BucketPolicy              BackofficeBucketPolicy             omsonaws-backoffice-796494496353
AWS::EC2::Instance                 BastionInstance                    i-04ea53e03672c8a6e
AWS::IAM::InstanceProfile          BastionProfile                     omsonaws-BastionProfile-kvl2w1AgmhNq
AWS::IAM::Role                     BastionRole                        omsonaws-BastionRole-K5e557WqdOFv
AWS::EC2::SecurityGroup            BastionSecurityGroup               sg-093af8c6e87533c6e
AWS::CloudWatch::Alarm             CashDlqAlarm                       omsonaws-cash-dead-letters
AWS::SQS::Queue                    CashEventsDlq                      https://sqs.us-east-1.amazonaws.com/796494496353/omsonaws-cash-events-dlq
AWS::Lambda::Function              CashEventsFunction                 omsonaws-cash-events
AWS::CloudWatch::Alarm             CashEventsFunctionErrorsAlarm      omsonaws-cash-events-errors
AWS::Logs::LogGroup                CashEventsLogGroup                 /aws/lambda/omsonaws-cash-events
AWS::Lambda::EventSourceMapping    CashEventsMapping                  5f726a56-e3b8-444c-9f45-dd01dfde7752
AWS::SQS::Queue                    CashEventsQueue                    https://sqs.us-east-1.amazonaws.com/796494496353/omsonaws-cash-events
AWS::Lambda::Function              CashFunction                       omsonaws-cash
AWS::CloudWatch::Alarm             CashFunctionErrorsAlarm            omsonaws-cash-errors
AWS::ApiGatewayV2::Integration     CashIntegration                    9xsepko
AWS::Logs::LogGroup                CashLogGroup                       /aws/lambda/omsonaws-cash
AWS::Scheduler::Schedule           CashOutboxSweepSchedule            omsonaws-cash-outbox-sweep
AWS::Lambda::Permission            CashPermission                     omsonaws-CashPermission-N1wHpuel68r3
AWS::ApiGatewayV2::Route           CashRoute                          sywgckd
AWS::Lambda::Function              ChatFunction                       omsonaws-chat
AWS::CloudWatch::Alarm             ChatFunctionErrorsAlarm            omsonaws-chat-errors
AWS::Bedrock::Guardrail            ChatGuardrail                      arn:aws:bedrock:us-east-1:796494496353:guardrail/a8z7av82kijl
AWS::Bedrock::GuardrailVersion     ChatGuardrailVersion               a8z7av82kijl|1
AWS::ApiGatewayV2::Integration     ChatIntegration                    8a56zfv
AWS::Logs::LogGroup                ChatLogGroup                       /aws/lambda/omsonaws-chat
AWS::Lambda::Permission            ChatPermission                     omsonaws-ChatPermission-DdqT4kIMYHVI
AWS::IAM::Role                     ChatRole                           omsonaws-ChatRole-JBNj2FiHNIZW
AWS::ApiGatewayV2::Route           ChatRoute                          zxrb21j
AWS::DynamoDB::Table               ChatTable                          omsonaws-chat
AWS::ECS::Cluster                  Cluster                            omsonaws
AWS::S3::Bucket                    CustomerBucket                     omsonaws-customer-796494496353
AWS::S3::BucketPolicy              CustomerBucketPolicy               omsonaws-customer-796494496353
AWS::CloudFront::Distribution      CustomerDistribution               EAFPF9WW7Y8LN
AWS::RDS::DBInstance               Database                           omsonaws-database-ylmwciz5nryj
AWS::SecretsManager::Secret        DbAuthSecret                       arn:aws:secretsmanager:us-east-1:796494496353:secret:omsonaws/db-auth-UU25ZD
AWS::SecretsManager::Secret        DbCashSecret                       arn:aws:secretsmanager:us-east-1:796494496353:secret:omsonaws/db-cash-dGSV2w
AWS::CloudWatch::Alarm             DbCpuAlarm                         omsonaws-db-high-cpu
AWS::ECS::TaskDefinition           DbDeployTask                       arn:aws:ecs:us-east-1:796494496353:task-definition/omsonaws-db-deploy:26
AWS::CloudWatch::Alarm             DbFreeMemoryAlarm                  omsonaws-db-low-memory
AWS::CloudWatch::Alarm             DbFreeStorageAlarm                 omsonaws-db-low-storage
AWS::EC2::SecurityGroupIngress     DbFromBastion                      sgr-01488238f1e3fdff6
AWS::SecretsManager::Secret        DbKycSecret                        arn:aws:secretsmanager:us-east-1:796494496353:secret:omsonaws/db-kyc-f5GWpc
AWS::SecretsManager::Secret        DbOrdersSecret                     arn:aws:secretsmanager:us-east-1:796494496353:secret:omsonaws/db-orders-lWenmD
AWS::SecretsManager::Secret        DbSecret                           arn:aws:secretsmanager:us-east-1:796494496353:secret:omsonaws/db-master-UD4ISz
AWS::EC2::SecurityGroup            DbSecurityGroup                    sg-02a264c00e0b0d400
AWS::RDS::DBSubnetGroup            DbSubnetGroup                      omsonaws-dbsubnetgroup-2w01nw8wxqui
AWS::CloudFront::Distribution      Distribution                       E1QCFQFM2XI5YI
AWS::EC2::VPCEndpoint              DynamoDbEndpoint                   vpce-005bd9053fc34d6ff
AWS::EC2::SecurityGroup            EndpointSecurityGroup              sg-0ff0ce1ffe54dfeac
AWS::SecretsManager::Secret        JwtSecret                          arn:aws:secretsmanager:us-east-1:796494496353:secret:omsonaws/jwt-signing-key-Koaej4
AWS::CloudWatch::Alarm             KycDlqAlarm                        omsonaws-kyc-dead-letters
AWS::SQS::Queue                    KycEventsDlq                       https://sqs.us-east-1.amazonaws.com/796494496353/omsonaws-kyc-events-dlq
AWS::Lambda::Function              KycEventsFunction                  omsonaws-kyc-events
AWS::CloudWatch::Alarm             KycEventsFunctionErrorsAlarm       omsonaws-kyc-events-errors
AWS::Logs::LogGroup                KycEventsLogGroup                  /aws/lambda/omsonaws-kyc-events
AWS::Lambda::EventSourceMapping    KycEventsMapping                   e3e62906-74c2-4ef2-8e68-636891d57158
AWS::SQS::Queue                    KycEventsQueue                     https://sqs.us-east-1.amazonaws.com/796494496353/omsonaws-kyc-events
AWS::Lambda::Function              KycFunction                        omsonaws-kyc
AWS::CloudWatch::Alarm             KycFunctionErrorsAlarm             omsonaws-kyc-errors
AWS::ApiGatewayV2::Integration     KycIntegration                     qaaozc0
AWS::Logs::LogGroup                KycLogGroup                        /aws/lambda/omsonaws-kyc
AWS::Scheduler::Schedule           KycOutboxSweepSchedule             omsonaws-kyc-outbox-sweep
AWS::Lambda::Permission            KycPermission                      omsonaws-KycPermission-FbfhTRRYoTAR
AWS::ApiGatewayV2::Route           KycRoute                           3ieoutr
AWS::IAM::Role                     LambdaRole                         omsonaws-LambdaRole-MtfyrLYT72GO
AWS::CloudWatch::Alarm             NotifyDlqAlarm                     omsonaws-notify-dead-letters
AWS::SQS::Queue                    NotifyEventsDlq                    https://sqs.us-east-1.amazonaws.com/796494496353/omsonaws-notify-events-dlq
AWS::Lambda::Function              NotifyEventsFunction               omsonaws-notify-events
AWS::CloudWatch::Alarm             NotifyEventsFunctionErrorsAlarm    omsonaws-notify-events-errors
AWS::Logs::LogGroup                NotifyEventsLogGroup               /aws/lambda/omsonaws-notify-events
AWS::Lambda::EventSourceMapping    NotifyEventsMapping                8ce61241-cae1-492a-bb4c-3c70f3ee3c17
AWS::SQS::Queue                    NotifyEventsQueue                  https://sqs.us-east-1.amazonaws.com/796494496353/omsonaws-notify-events
AWS::Lambda::Function              NotifyFunction                     omsonaws-notify
AWS::CloudWatch::Alarm             NotifyFunctionErrorsAlarm          omsonaws-notify-errors
AWS::ApiGatewayV2::Integration     NotifyIntegration                  1vksefj
AWS::Logs::LogGroup                NotifyLogGroup                     /aws/lambda/omsonaws-notify
AWS::Lambda::Permission            NotifyPermission                   omsonaws-NotifyPermission-VZz5vzPFwqw6
AWS::IAM::Role                     NotifyRole                         omsonaws-NotifyRole-Xd6pNZ4zRZTn
AWS::ApiGatewayV2::Route           NotifyRoute                        7d67xsq
AWS::DynamoDB::Table               NotifyTable                        omsonaws-notify
AWS::S3::Bucket                    OnboardingBucket                   omsonaws-onboarding-796494496353
AWS::S3::BucketPolicy              OnboardingBucketPolicy             omsonaws-onboarding-796494496353
AWS::CloudFront::Distribution      OnboardingDistribution             E3T8FDV20YYZTU
AWS::CloudWatch::Alarm             OrdersDlqAlarm                     omsonaws-orders-dead-letters
AWS::SQS::Queue                    OrdersEventsDlq                    https://sqs.us-east-1.amazonaws.com/796494496353/omsonaws-orders-events-dlq
AWS::Lambda::Function              OrdersEventsFunction               omsonaws-orders-events
AWS::CloudWatch::Alarm             OrdersEventsFunctionErrorsAlarm    omsonaws-orders-events-errors
AWS::Logs::LogGroup                OrdersEventsLogGroup               /aws/lambda/omsonaws-orders-events
AWS::Lambda::EventSourceMapping    OrdersEventsMapping                5eac2291-da1e-48dc-b206-5cdeb01963e3
AWS::SQS::Queue                    OrdersEventsQueue                  https://sqs.us-east-1.amazonaws.com/796494496353/omsonaws-orders-events
AWS::Lambda::Function              OrdersFunction                     omsonaws-orders
AWS::CloudWatch::Alarm             OrdersFunctionErrorsAlarm          omsonaws-orders-errors
AWS::ApiGatewayV2::Integration     OrdersIntegration                  dbck8lj
AWS::Logs::LogGroup                OrdersLogGroup                     /aws/lambda/omsonaws-orders
AWS::Scheduler::Schedule           OrdersOutboxSweepSchedule          omsonaws-orders-outbox-sweep
AWS::Lambda::Permission            OrdersPermission                   omsonaws-OrdersPermission-sO0rQEluTDdr
AWS::ApiGatewayV2::Route           OrdersRoute                        ldwuxnj
AWS::IAM::ManagedPolicy            RateLimitPolicy                    arn:aws:iam::796494496353:policy/omsonaws-RateLimitPolicy-gH1kOwVRpaH2
AWS::DynamoDB::Table               RateLimitTable                     omsonaws-ratelimit
AWS::IAM::Role                     SchedulerRole                      omsonaws-SchedulerRole-rSLgVzcvLBmm
AWS::ApiGatewayV2::Api             ServicesApi                        n1i4e785ml
AWS::ApiGatewayV2::Stage           ServicesApiStage                   $default
AWS::CloudFront::OriginAccessControl SiteOriginAccessControl            E3TNP6WDNUUJ2S
AWS::SecretsManager::Secret        SmsGatewaySecret                   arn:aws:secretsmanager:us-east-1:796494496353:secret:omsonaws/sms-gateway-5S4JXB
AWS::CloudFront::Function          SpaRewriteArcFunction              arn:aws:cloudfront::796494496353:function/omsonaws-spa-rewrite-arc
AWS::CloudFront::Function          SpaRewriteFunction                 arn:aws:cloudfront::796494496353:function/omsonaws-spa-rewrite
AWS::EC2::VPCEndpoint              SqsEndpoint                        vpce-0a2d28f2a83603e4b
AWS::IAM::Role                     TaskExecutionRole                  omsonaws-TaskExecutionRole-GACg9gCvv2aM
AWS::IAM::Role                     TaskRole                           omsonaws-TaskRole-bOYwI5biDpPz
AWS::Logs::LogGroup                TasksLogGroup                      /omsonaws/ecs
AWS::EC2::SecurityGroup            TasksSecurityGroup                 sg-0e6908d6149987e0c
AWS::WAFv2::WebACL                 WebAcl                             omsonaws-web|d56ce4bc-c310-489f-a1a0-135e530a1518|CLOUDFRONT
AWS::EC2::VPCEndpoint              XRayEndpoint                       vpce-08bb0c4e94c67be13
AWS::XRay::Group                   XRayGroupAlc                       arn:aws:xray:us-east-1:796494496353:group/omsonaws-alc/CNP6PJOJSHFCJ7LEMCQZQQCXR5DX4CDW5LW4KUXUYFIGL2J3IASA
AWS::XRay::Group                   XRayGroupArc                       arn:aws:xray:us-east-1:796494496353:group/omsonaws-arc/LZQKEUCXVJAC4FCLJT2JCLK2M6RQYCAY55LJVE3QU2P6NE6KTU5A
AWS::XRay::SamplingRule            XRaySamplingRule                   arn:aws:xray:us-east-1:796494496353:sampling-rule/omsonaws-all
```
### omsonaws-bootstrap
```
AWS::S3::Bucket                    ArtifactsBucket                    omsonaws-artifacts-796494496353
AWS::IAM::Role                     CloudFormationExecutionRole        OMSOnAWS-CloudFormationExecution
AWS::ECR::Repository               DbDeployRepository                 omsonaws/db-deploy
AWS::IAM::Policy                   GitHubDeployPolicy                 omson-GitHu-G4vg3hFyng9S
AWS::ECR::Repository               JobsRepository                     omsonaws/jobs
```
